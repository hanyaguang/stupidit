import re
from pathlib import Path
from urllib.parse import quote

from django.conf import settings
from django.db import transaction
from django.http import FileResponse
from django.utils import timezone
from rest_framework.permissions import AllowAny
from rest_framework.response import Response
from rest_framework.views import APIView

from api import models

SETUP_NAME = re.compile(r"^信息系统安装程序-(\d+\.\d+\.\d+)\.exe$")
MACOS_NAME = re.compile(r"^信息系统安装程序-(\d+\.\d+\.\d+)(?:-arm64)?\.pkg$")

REPORT_FIELDS = (
    ("hostname", "计算机名", 64),
    ("ip", "IP", 64),
    ("computerusernames", "系统用户名", 128),
    ("cpu", "CPU", 160),
    ("ram", "内存", 64),
    ("graphiccard", "显卡", 160),
    ("motherboard", "主板", 160),
    ("model", "型号", 160),
    ("sn", "SN", 128),
)


class AgentReportView(APIView):
    def post(self, request):
        cleaned = {}
        errors = {}
        for name, label, limit in REPORT_FIELDS:
            value = request.data.get(name)
            if not isinstance(value, str):
                errors[name] = f"请填写{label}"
                continue
            value = value.strip()
            if not value:
                errors[name] = f"请填写{label}"
            elif len(value) > limit:
                errors[name] = f"{label}不能超过 {limit} 个字符"
            else:
                cleaned[name] = value
        code = request.data.get("company_code")
        if not isinstance(code, str) or not code.strip():
            errors["company_code"] = "请填写公司代码"
            code = ""
        else:
            code = code.strip().upper()
            if len(code) > 32:
                errors["company_code"] = "公司代码不能超过 32 个字符"
        if errors:
            return Response(errors, status=400)

        firm = models.firm.objects.filter(code__iexact=code).first()
        if firm is None:
            return Response({"company_code": "公司代码不存在"}, status=400)

        interval = read_interval(request.data.get("interval_minutes"))
        sn = cleaned["sn"]
        with transaction.atomic():
            computer = (
                models.computers.objects.select_for_update()
                .filter(sn__iexact=sn)
                .order_by("id")
                .first()
            )
            created = computer is None
            if created:
                computer = models.computers(purchasedate=None)
            for name, value in cleaned.items():
                setattr(computer, name, value)
            computer.firm = firm
            computer.last_seen = timezone.now()
            computer.report_interval = interval
            device_key = request.data.get("device_key")
            if isinstance(device_key, str):
                device_key = device_key.strip()
                if device_key and len(device_key) <= 64 and not computer.device_key:
                    computer.device_key = device_key
            computer.save()

        return Response({
            "id": computer.id,
            "created": created,
            "hostname": computer.hostname,
            "sn": computer.sn,
            "firm": firm.id,
            "firm_name": firm.name,
            "firm_code": firm.code,
            "online": computer.presence(),
        })


def setup_directories():
    root = Path(settings.AGENT_SETUP_DIR)
    return [root, root.parent / "macos" / "dist"]


def latest_named(pattern):
    best = None
    best_key = None
    for directory in setup_directories():
        if not directory.is_dir():
            continue
        for path in directory.iterdir():
            match = pattern.fullmatch(path.name)
            if match is None or not path.is_file():
                continue
            key = tuple(int(part) for part in match.group(1).split("."))
            if best_key is None or key > best_key:
                best = path
                best_key = key
    return best


def latest_setup():
    return latest_named(SETUP_NAME)


def latest_macos_setup():
    return latest_named(MACOS_NAME)


VERSION_RE = re.compile(r"^\d+\.\d+\.\d+$")
MAX_SETUP_BYTES = 200 * 1024 * 1024


def describe_setup(path, pattern):
    if path is None:
        return {"ready": False, "filename": "", "version": "", "size": 0}
    match = pattern.fullmatch(path.name)
    return {
        "ready": True,
        "filename": path.name,
        "version": match.group(1) if match else "",
        "size": path.stat().st_size,
    }


def version_from_upload(upload_name, given):
    given = (given or "").strip()
    if VERSION_RE.fullmatch(given):
        return given
    found = re.findall(r"\d+\.\d+\.\d+", upload_name or "")
    if found and VERSION_RE.fullmatch(found[-1]):
        return found[-1]
    return ""


def replace_setup(platform, upload, version):
    if platform == "windows":
        suffix = ".exe"
        magic = b"MZ"
        pattern = SETUP_NAME
        reject = "请上传 .exe 安装包"
    elif platform == "macos":
        suffix = ".pkg"
        magic = b"xar!"
        pattern = MACOS_NAME
        reject = "请上传 .pkg 安装包"
    else:
        return None, "没有这种客户端"
    name = getattr(upload, "name", "") or ""
    if not name.lower().endswith(suffix):
        return None, reject
    size = getattr(upload, "size", 0) or 0
    if size < 1024 or size > MAX_SETUP_BYTES:
        return None, "安装包大小不合适"
    head = upload.read(len(magic))
    upload.seek(0)
    if not head.startswith(magic):
        return None, "安装包文件格式不正确"
    version = version_from_upload(name, version)
    if not version:
        return None, "请填写版本号，例如 1.2.0"
    root = Path(settings.AGENT_SETUP_DIR)
    root.mkdir(parents=True, exist_ok=True)
    dest = root / f"信息系统安装程序-{version}{suffix}"
    partial = dest.with_name(dest.name + ".part")
    try:
        with partial.open("wb") as handle:
            for chunk in upload.chunks():
                handle.write(chunk)
        partial.replace(dest)
    except Exception:
        partial.unlink(missing_ok=True)
        raise
    dest_resolved = dest.resolve()
    for directory in setup_directories():
        if not directory.is_dir():
            continue
        for path in list(directory.iterdir()):
            if not path.is_file() or not pattern.fullmatch(path.name):
                continue
            if path.resolve() == dest_resolved:
                continue
            path.unlink()
    return dest, None


class AgentUpdateView(APIView):
    def get(self, request):
        path = latest_setup()
        if path is None:
            return Response({"detail": "安装包还没有准备好"}, status=503)
        version = SETUP_NAME.fullmatch(path.name).group(1)
        return Response({
            "version": version,
            "size": path.stat().st_size,
            "filename": path.name,
        })


def attachment(path):
    response = FileResponse(path.open("rb"), content_type="application/octet-stream")
    response["Content-Disposition"] = f"attachment; filename*=UTF-8''{quote(path.name)}"
    response["Cache-Control"] = "no-store"
    return response


class AgentUpdateDownloadView(APIView):
    def get(self, request):
        path = latest_setup()
        if path is None:
            return Response({"detail": "安装包还没有准备好"}, status=503)
        return attachment(path)


class PublicDownloadView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def get(self, request, platform):
        if platform == "windows":
            path = latest_setup()
        elif platform == "macos":
            path = latest_macos_setup()
        else:
            return Response({"detail": "没有这种客户端"}, status=404)
        if path is None:
            return Response({"detail": "安装包还没有准备好"}, status=503)
        return attachment(path)


def read_interval(value):
    if isinstance(value, bool) or value is None or value == "":
        return 30
    if isinstance(value, str):
        value = value.strip()
    try:
        minutes = int(value)
    except (TypeError, ValueError):
        return 30
    return min(1440, max(5, minutes))
