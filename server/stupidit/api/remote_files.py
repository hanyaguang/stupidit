import json
import secrets
from pathlib import Path
from urllib.parse import quote

from django.conf import settings
from django.http import HttpResponse
from rest_framework.response import Response
from rest_framework.views import APIView

from api import models


def device_key(request):
    key = request.headers.get("X-Device-Key", "").strip()
    if not key or len(key) > 64:
        return ""
    return key

FOLDERS = {"desktop": "桌面", "documents": "文档", "downloads": "下载"}
MAX_LIST = 200


def clean_name(value):
    if not isinstance(value, str):
        return ""
    if "/" in value or "\\" in value:
        return ""
    name = value.strip().rstrip(".")
    if not name or name in {".", ".."} or len(name) > 180:
        return ""
    if any(char in name for char in '<>:"|?*') or "\x00" in name:
        return ""
    return name


def blob_path(stored):
    if not stored or not stored.isalnum():
        return None
    root = Path(settings.REMOTE_FILE_DIR).resolve()
    path = (root / stored).resolve()
    if path.parent != root:
        return None
    return path


def remove_blob(item):
    path = blob_path(item.stored)
    if path is not None and path.exists():
        path.unlink()
    if item.stored:
        item.stored = ""


def discard_session_files(session):
    for item in session.transfers.all():
        remove_blob(item)
        if item.stored == "" and item.state != "done":
            item.state = "done"
            item.save(update_fields=["stored", "state"])
        elif item.stored == "":
            item.save(update_fields=["stored"])


def open_session(request, session_id):
    session = (
        models.RemoteSession.objects.select_related("computer")
        .filter(pk=session_id, requester=request.user)
        .first()
    )
    if session is None:
        return None, Response({"detail": "不能查看这个会话"}, status=404)
    session.expire_if_needed()
    if session.state not in {"accepted", "active"}:
        return None, Response({"detail": "远程控制还没有连上"}, status=409)
    return session, None


def open_agent_transfer(request, transfer_id):
    key = device_key(request)
    item = (
        models.RemoteTransfer.objects.select_related("session", "session__computer")
        .filter(pk=transfer_id)
        .first()
    )
    if item is None or not key or item.session.computer.device_key != key:
        return None, Response({"detail": "不能传输这个文件"}, status=403)
    item.session.expire_if_needed()
    if item.session.state not in {"accepted", "active"}:
        return None, Response({"detail": "不能传输这个文件"}, status=403)
    return item, None


def transfer_data(item):
    files = []
    if item.kind == "list" and item.payload:
        try:
            parsed = json.loads(item.payload)
        except json.JSONDecodeError:
            parsed = []
        if isinstance(parsed, list):
            files = parsed
    return {
        "id": item.id,
        "kind": item.kind,
        "folder": item.folder,
        "name": item.name,
        "size": item.size,
        "state": item.state,
        "message": item.message,
        "files": files,
    }


def save_blob(item, data):
    if len(data) > settings.REMOTE_FILE_MAX:
        return False
    root = Path(settings.REMOTE_FILE_DIR)
    root.mkdir(parents=True, exist_ok=True)
    stored = secrets.token_hex(16)
    path = root / stored
    path.write_bytes(data)
    item.stored = stored
    item.size = len(data)
    return True


class TransferListView(APIView):
    def post(self, request, session_id):
        session, error = open_session(request, session_id)
        if error:
            return error
        upload = request.FILES.get("file")
        if upload is not None:
            folder = request.data.get("folder") or request.POST.get("folder")
            if folder not in FOLDERS:
                return Response({"folder": "请选择桌面、文档或下载"}, status=400)
            name = clean_name(upload.name)
            if not name:
                return Response({"file": "这个文件名不能使用"}, status=400)
            if upload.size > settings.REMOTE_FILE_MAX:
                return Response({"file": "文件不能超过 32 MB"}, status=400)
            item = models.RemoteTransfer(session=session, kind="push", folder=folder, name=name)
            if not save_blob(item, upload.read()):
                return Response({"file": "文件不能超过 32 MB"}, status=400)
            item.save()
            return Response(transfer_data(item), status=201)
        kind = request.data.get("kind")
        folder = request.data.get("folder")
        if kind not in {"pull", "list"} or folder not in FOLDERS:
            return Response({"folder": "请选择桌面、文档或下载"}, status=400)
        name = ""
        if kind == "pull":
            name = clean_name(request.data.get("name"))
            if not name:
                return Response({"file": "这个文件名不能使用"}, status=400)
        item = models.RemoteTransfer.objects.create(session=session, kind=kind, folder=folder, name=name)
        return Response(transfer_data(item), status=201)


class TransferDetailView(APIView):
    def get(self, request, session_id, transfer_id):
        session, error = open_session(request, session_id)
        if error:
            return error
        item = session.transfers.filter(pk=transfer_id).first()
        if item is None:
            return Response({"detail": "文件不存在"}, status=404)
        return Response(transfer_data(item))


class TransferDownloadView(APIView):
    def get(self, request, session_id, transfer_id):
        session, error = open_session(request, session_id)
        if error:
            return error
        item = session.transfers.filter(pk=transfer_id, kind="pull", state="ready").first()
        path = blob_path(item.stored) if item is not None else None
        if item is None or path is None or not path.exists():
            return Response({"detail": "文件不存在"}, status=404)
        data = path.read_bytes()
        path.unlink()
        item.stored = ""
        item.state = "done"
        item.save(update_fields=["stored", "state"])
        response = HttpResponse(data, content_type="application/octet-stream")
        response["Content-Disposition"] = f"attachment; filename*=UTF-8''{quote(item.name)}"
        return response


class AgentTransferView(APIView):
    def get(self, request, transfer_id):
        item, error = open_agent_transfer(request, transfer_id)
        if error:
            return error
        if item.state != "pending":
            return Response({"detail": "这个文件已经传完"}, status=409)
        return Response({
            "id": item.id,
            "kind": item.kind,
            "folder": item.folder,
            "name": item.name,
            "size": item.size,
        })


class AgentTransferContentView(APIView):
    def get(self, request, transfer_id):
        item, error = open_agent_transfer(request, transfer_id)
        if error:
            return error
        path = blob_path(item.stored)
        if item.kind != "push" or item.state != "pending" or path is None or not path.exists():
            return Response({"detail": "文件不存在"}, status=404)
        data = path.read_bytes()
        return HttpResponse(data, content_type="application/octet-stream")


class AgentTransferResultView(APIView):
    def post(self, request, transfer_id):
        item, error = open_agent_transfer(request, transfer_id)
        if error:
            return error
        if item.state != "pending":
            return Response({"detail": "这个文件已经传完"}, status=409)
        if item.kind == "push":
            ok = request.data.get("ok") is True
            item.state = "done" if ok else "failed"
            item.message = f"已保存到{FOLDERS.get(item.folder, '电脑')}" if ok else clean_message(request.data.get("message"))
            if ok:
                remove_blob(item)
            item.save(update_fields=["state", "message", "stored"])
            return Response(transfer_data(item))
        if item.kind == "list":
            files, failed = clean_files(request.data.get("files"))
            if failed:
                item.state = "failed"
                item.message = "无法读取这个文件夹"
            else:
                item.state = "ready"
                item.payload = json.dumps(files, ensure_ascii=False)
            item.save(update_fields=["state", "message", "payload"])
            return Response(transfer_data(item))
        upload = request.FILES.get("file")
        if upload is None:
            item.state = "failed"
            item.message = clean_message(request.data.get("message")) or "找不到这个文件"
            item.save(update_fields=["state", "message"])
            return Response(transfer_data(item))
        if upload.size > settings.REMOTE_FILE_MAX or not save_blob(item, upload.read()):
            item.state = "failed"
            item.message = "文件不能超过 32 MB"
            item.save(update_fields=["state", "message"])
            return Response(transfer_data(item))
        item.state = "ready"
        item.save()
        return Response(transfer_data(item))


def clean_message(value):
    if not isinstance(value, str):
        return "文件传输失败"
    text = " ".join(value.split())
    if not text:
        return "文件传输失败"
    return text[:200]


def clean_files(value):
    if not isinstance(value, list):
        return [], True
    files = []
    for entry in value[:MAX_LIST]:
        if not isinstance(entry, dict):
            continue
        name = clean_name(entry.get("name"))
        try:
            size = int(entry.get("size"))
        except (TypeError, ValueError):
            continue
        if not name or size < 0:
            continue
        files.append({"name": name, "size": size})
    return files, False
