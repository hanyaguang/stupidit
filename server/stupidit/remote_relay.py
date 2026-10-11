"""把浏览器 noVNC 和 Windows 客户端的 VNC 字节互相转发。

本机开发时监听 127.0.0.1:8011。生产环境由 Caddy 把 /remote/* 转到这个端口，
并把 REMOTE_AGENT_WS_BASE 设成 wss://站点地址。
"""

import argparse
import asyncio
import base64
import hashlib
import os
import urllib.error
import urllib.request
from urllib.parse import parse_qs, urlparse

GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
sessions = {}
lock = asyncio.Lock()


class Socket:
    def __init__(self, reader, writer, leftover):
        self.reader = reader
        self.writer = writer
        self.buffer = bytearray(leftover)

    async def read(self, size):
        while len(self.buffer) < size:
            chunk = await self.reader.read(65536)
            if not chunk:
                return None
            self.buffer.extend(chunk)
        data = bytes(self.buffer[:size])
        del self.buffer[:size]
        return data

    async def frame(self):
        payload = b""
        opcode = None
        while True:
            header = await self.read(2)
            if header is None:
                return None
            fin = header[0] & 0x80
            current = header[0] & 0x0F
            masked = header[1] & 0x80
            length = header[1] & 0x7F
            if length == 126:
                extra = await self.read(2)
                if extra is None:
                    return None
                length = int.from_bytes(extra, "big")
            elif length == 127:
                extra = await self.read(8)
                if extra is None:
                    return None
                length = int.from_bytes(extra, "big")
            mask = b""
            if masked:
                mask = await self.read(4)
                if mask is None:
                    return None
            data = await self.read(length) if length else b""
            if data is None:
                return None
            if mask:
                data = bytes(item ^ mask[index % 4] for index, item in enumerate(data))
            if current != 0:
                opcode = current
                payload = data
            else:
                payload += data
            if fin:
                return opcode, payload

    async def send(self, opcode, payload):
        header = bytearray([0x80 | opcode])
        size = len(payload)
        if size < 126:
            header.append(size)
        elif size < 65536:
            header.append(126)
            header.extend(size.to_bytes(2, "big"))
        else:
            header.append(127)
            header.extend(size.to_bytes(8, "big"))
        self.writer.write(bytes(header) + payload)
        await self.writer.drain()


def django_ok(base, session_id, role, token, device_key):
    request = urllib.request.Request(
        f"{base}/api/remote/sessions/{session_id}/stream-auth/?role={role}",
        headers={
            "Authorization": f"Token {token}",
            "X-Device-Key": device_key,
        },
    )
    try:
        with urllib.request.urlopen(request, timeout=5) as response:
            return response.status == 200
    except (urllib.error.URLError, TimeoutError):
        return False


def django_finish(base, session_id):
    request = urllib.request.Request(
        f"{base}/api/remote/sessions/{session_id}/finish/",
        data=b"{}",
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    try:
        urllib.request.urlopen(request, timeout=5).close()
    except (urllib.error.URLError, TimeoutError):
        pass


async def close_writer(writer):
    if writer is None:
        return
    try:
        writer.close()
        await writer.wait_closed()
    except Exception:
        pass


async def join(session_id, role, socket, finish):
    async with lock:
        room = sessions.setdefault(session_id, {"agent": None, "viewer": None, "started": False, "closed": False})
        previous = room.get(role)
        room[role] = socket
    if previous is not None:
        await close_writer(previous.writer)
    try:
        await bridge(session_id, role, socket)
    finally:
        async with lock:
            room = sessions.get(session_id)
            mine = room and room.get(role) is socket
            if mine:
                room[role] = None
                already = room["closed"]
                room["closed"] = True
            else:
                already = True
        if mine and not already:
            other = "viewer" if role == "agent" else "agent"
            async with lock:
                peer = sessions.get(session_id, {}).get(other)
            if peer is not None:
                await close_writer(peer.writer)
            await asyncio.to_thread(finish, session_id)


async def bridge(session_id, role, socket):
    if role == "agent":
        while True:
            async with lock:
                room = sessions.get(session_id)
                viewer = room.get("viewer") if room else None
            if viewer is not None:
                break
            await asyncio.sleep(0.05)
        await socket.send(1, b"start")
    while True:
        item = await socket.frame()
        if item is None:
            return
        opcode, payload = item
        if opcode == 8:
            return
        if opcode == 9:
            await socket.send(10, payload)
            continue
        if opcode != 2:
            continue
        async with lock:
            room = sessions.get(session_id)
            if room is None:
                return
            if role == "agent" and not room["started"]:
                room["started"] = True
            peer = room["viewer"] if role == "agent" else room["agent"]
            started = room["started"]
        if peer is None or not started:
            continue
        await peer.send(2, payload)


async def handle(reader, writer, authorize, finish):
    try:
        preface = b""
        while b"\r\n\r\n" not in preface:
            chunk = await reader.read(4096)
            if not chunk:
                return
            preface += chunk
            if len(preface) > 65536:
                return
        head, leftover = preface.split(b"\r\n\r\n", 1)
        lines = head.decode("iso-8859-1", "replace").split("\r\n")
        target = lines[0].split(" ")[1]
        headers = {}
        for line in lines[1:]:
            if ":" in line:
                name, value = line.split(":", 1)
                headers[name.strip().lower()] = value.strip()
        parsed = urlparse(target)
        parts = [part for part in parsed.path.split("/") if part]
        query = parse_qs(parsed.query)
        if len(parts) != 3 or parts[0] != "remote" or parts[1] not in {"agent", "view"}:
            writer.write(b"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n")
            await writer.drain()
            return
        role = "agent" if parts[1] == "agent" else "viewer"
        session_id = int(parts[2])
        token = query.get("token", [""])[0]
        if not token and headers.get("authorization", "").lower().startswith("token "):
            token = headers["authorization"].split(" ", 1)[1].strip()
        device = headers.get("x-device-key", "")
        allowed = await asyncio.to_thread(authorize, session_id, role, token, device)
        key = headers.get("sec-websocket-key", "")
        if not allowed or not key:
            writer.write(b"HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\n\r\n")
            await writer.drain()
            return
        accept = base64.b64encode(hashlib.sha1((key + GUID).encode("ascii")).digest()).decode("ascii")
        writer.write(
            "HTTP/1.1 101 Switching Protocols\r\n"
            "Upgrade: websocket\r\n"
            "Connection: Upgrade\r\n"
            f"Sec-WebSocket-Accept: {accept}\r\n\r\n".encode("ascii")
        )
        await writer.drain()
        await join(session_id, role, Socket(reader, writer, leftover), finish)
    except Exception as error:
        print(f"remote relay error: {type(error).__name__}: {error}", flush=True)
    finally:
        await close_writer(writer)


async def serve(host, port, authorize, finish):
    async def client(reader, writer):
        await handle(reader, writer, authorize, finish)

    server = await asyncio.start_server(client, host, port, limit=8 * 1024 * 1024)
    async with server:
        await server.serve_forever()


async def selftest():
    seen = {}

    def authorize(session_id, role, token, device_key):
        seen["auth"] = (session_id, role, token, device_key)
        return token == "ok"

    finished = []
    server = await asyncio.start_server(
        lambda reader, writer: handle(reader, writer, authorize, finished.append),
        "127.0.0.1",
        0,
        limit=8 * 1024 * 1024,
    )
    port = server.sockets[0].getsockname()[1]

    async def open_socket(path):
        reader, writer = await asyncio.open_connection("127.0.0.1", port)
        key = base64.b64encode(b"selftest-key-12345").decode("ascii")
        writer.write(
            f"GET {path} HTTP/1.1\r\nHost: 127.0.0.1\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n".encode("ascii")
        )
        await writer.drain()
        preface = b""
        while b"\r\n\r\n" not in preface:
            preface += await reader.read(4096)
        if b"101 " not in preface.split(b"\r\n", 1)[0]:
            raise RuntimeError(preface.decode("iso-8859-1", "replace"))
        head, leftover = preface.split(b"\r\n\r\n", 1)
        return Socket(reader, writer, leftover)

    async def run():
        viewer = await open_socket("/remote/view/7?token=ok")
        agent = await open_socket("/remote/agent/7?token=ok")
        started = await agent.frame()
        if started != (1, b"start"):
            raise RuntimeError(started)
        await agent.send(2, b"RFB")
        echoed = await viewer.frame()
        if echoed != (2, b"RFB"):
            raise RuntimeError(echoed)
        await viewer.send(2, b"OK")
        reply = await agent.frame()
        if reply != (2, b"OK"):
            raise RuntimeError(reply)
        writer_close = agent.writer
        writer_close.close()
        await writer_close.wait_closed()
        await asyncio.sleep(0.2)

    await run()
    server.close()
    await server.wait_closed()
    if finished != [7]:
        raise RuntimeError(finished)
    print("relay selftest ok")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8011)
    parser.add_argument("--django", default=os.environ.get("REMOTE_DJANGO", "http://127.0.0.1:8000"))
    parser.add_argument("--selftest", action="store_true")
    args = parser.parse_args()
    if args.selftest:
        asyncio.run(selftest())
        return
    base = args.django.rstrip("/")

    def authorize(session_id, role, token, device_key):
        api_role = "agent" if role == "agent" else "viewer"
        return django_ok(base, session_id, api_role, token, device_key)

    def finish(session_id):
        django_finish(base, session_id)

    asyncio.run(serve(args.host, args.port, authorize, finish))


if __name__ == "__main__":
    main()
