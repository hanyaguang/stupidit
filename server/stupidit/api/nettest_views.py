import io
import json
import re
import secrets
import zipfile
from datetime import timedelta
from urllib.parse import quote, urlsplit

from django.conf import settings
from django.db.models.functions import Lower
from django.http import HttpResponse
from django.shortcuts import get_object_or_404
from django.utils import timezone
from django.utils.dateparse import parse_datetime
from rest_framework.permissions import AllowAny
from rest_framework.response import Response
from rest_framework.views import APIView

from api import models
from api.access import ensure_firm, limit_by_firm

HOST_RE = re.compile(r"^[A-Za-z0-9](?:[A-Za-z0-9.-]{0,251}[A-Za-z0-9])?$")
KIND_LABELS = {
    "ping": "连通",
    "tracert": "路由",
    "adapter": "网卡",
    "smb": "共享拷贝",
}
PASS_HOURS = 24
SLOT_MAGIC = b"STUPIDIT-NETTEST-SLOT-V1\n"
SLOT_PAYLOAD = 512


def clean_host(value, label):
    if not isinstance(value, str):
        return None, f"请填写{label}"
    value = value.strip()
    if not value:
        return None, f"请填写{label}"
    if ".." in value or not HOST_RE.fullmatch(value):
        return None, f"{label}格式不正确"
    return value, None


def clean_unc(value):
    if not isinstance(value, str):
        return None, "请填写共享文件夹"
    value = value.strip().replace("/", "\\")
    if not value.startswith("\\\\") or ".." in value:
        return None, "共享文件夹需要写成 \\\\服务器\\共享\\目录"
    parts = [part.strip() for part in value[2:].split("\\")]
    if any(not part or any(char in part for char in ':*?"<>|') for part in parts):
        return None, "共享文件夹路径不正确"
    if len(parts) < 2:
        return None, "共享文件夹至少要包含服务器和共享名"
    if len(parts) > 8:
        return None, "共享文件夹层级过多"
    return "\\\\" + "\\".join(parts), None


def clean_filename(value):
    if not isinstance(value, str):
        return None, "请填写文件名"
    value = value.strip()
    if not value or any(char in value for char in '\\/:*?"<>|') or value in {".", ".."}:
        return None, "文件名不正确"
    if len(value) > 128:
        return None, "文件名不能超过 128 个字符"
    return value, None


def clean_shares(value):
    if value is None:
        value = []
    if not isinstance(value, list):
        return None, {"shares": "共享文件格式不正确"}
    if len(value) > 8:
        return None, {"shares": "最多添加 8 个共享文件"}
    cleaned = []
    errors = []
    for index, item in enumerate(value, start=1):
        if not isinstance(item, dict):
            errors.append(f"第 {index} 个共享文件格式不正确")
            continue
        unc, unc_error = clean_unc(item.get("unc"))
        filename, name_error = clean_filename(item.get("filename"))
        if unc_error or name_error:
            errors.append(f"第 {index} 个共享：" + "，".join(part for part in (unc_error, name_error) if part))
            continue
        cleaned.append({"unc": unc, "filename": filename})
    if errors:
        return None, {"shares": "；".join(errors)}
    return cleaned, None


def clean_server_base(value):
    if not isinstance(value, str):
        return None, "请填写后台地址"
    value = value.strip().rstrip("/")
    parsed = urlsplit(value)
    if parsed.scheme not in {"http", "https"} or not parsed.hostname or parsed.username or parsed.password:
        return None, "后台地址需要写成 http://服务器:端口"
    if parsed.path not in {"", "/"} or parsed.query or parsed.fragment:
        return None, "后台地址不要带路径"
    port = f":{parsed.port}" if parsed.port else ""
    return f"{parsed.scheme}://{parsed.hostname}{port}", None


def firm_from_id(firm_id):
    if firm_id in (None, "", 0, "0"):
        return None
    return get_object_or_404(models.firm, pk=firm_id)


def firm_from_code(code):
    if not isinstance(code, str) or not code.strip():
        return None, Response({"company_code": "请填写公司代码"}, status=400)
    code = code.strip().upper()
    if len(code) > 32:
        return None, Response({"company_code": "公司代码不能超过 32 个字符"}, status=400)
    firm = models.firm.objects.filter(code__iexact=code).first()
    if firm is None:
        return None, Response({"company_code": "公司代码不存在"}, status=400)
    return firm, None


def profile_for_firm(firm):
    if firm is None:
        return models.NetworkTestProfile.objects.filter(firm__isnull=True).order_by("id").first()
    return models.NetworkTestProfile.objects.filter(firm=firm).first()


def save_profile(firm, ping_host, tracert_host, shares):
    profile = profile_for_firm(firm)
    if profile is None:
        return models.NetworkTestProfile.objects.create(
            firm=firm,
            ping_host=ping_host,
            tracert_host=tracert_host,
            shares=shares,
        )
    profile.ping_host = ping_host
    profile.tracert_host = tracert_host
    profile.shares = shares
    profile.save(update_fields=["ping_host", "tracert_host", "shares"])
    return profile


def profile_data(firm, profile=None):
    return {
        "firm": firm.id if firm else 0,
        "firm_name": firm.name if firm else "未归属公司",
        "firm_code": firm.code if firm else "",
        "ping_host": profile.ping_host if profile else "",
        "tracert_host": profile.tracert_host if profile else "",
        "shares": profile.shares if profile else [],
    }


def pass_data(item):
    return {
        "id": item.id,
        "firm": item.firm_id or 0,
        "firm_name": item.firm.name if item.firm_id else "未归属公司",
        "server_base": item.server_base,
        "token": item.token,
        "download_url": f"{item.server_base}/api/nettest/download/{item.token}/",
        "created_at": item.created_at,
        "expires_at": item.expires_at,
    }


def record_data(item):
    return {
        "id": item.id,
        "kind": item.kind,
        "kind_label": KIND_LABELS.get(item.kind, item.kind),
        "title": item.title,
        "ok": item.ok,
        "summary": item.summary,
        "detail": item.detail,
    }


def computers_by_hostname(hostnames):
    keys = {hostname.casefold() for hostname in hostnames if hostname}
    if not keys:
        return {}
    matched = {}
    queryset = models.computers.objects.select_related("firm").annotate(name_key=Lower("hostname")).filter(name_key__in=list(keys)).order_by("id")
    for computer in queryset:
        key = computer.hostname.casefold()
        if key in keys and key not in matched:
            matched[key] = computer
    return matched


def computer_label(hostname, matched):
    computer = matched.get((hostname or "").casefold())
    if computer is None:
        return "未登记"
    if computer.firm_id is None:
        return "未归属公司"
    return computer.firm.name


def run_data(item, matched=None):
    if matched is None:
        matched = computers_by_hostname([item.hostname])
    return {
        "id": item.id,
        "firm": item.firm_id or 0,
        "firm_name": item.firm.name if item.firm_id else "未归属公司",
        "computer_label": computer_label(item.hostname, matched),
        "hostname": item.hostname,
        "windows_user": item.windows_user,
        "tested_at": item.tested_at,
        "received_at": item.received_at,
        "records": [record_data(record) for record in item.records.all()],
    }


def active_pass(token):
    if not token:
        return None
    item = models.NetworkTestPass.objects.select_related("firm", "firm__nettest_profile").filter(token=token).first()
    if item is None or not item.active:
        return None
    return item


def token_from_header(request):
    header = request.headers.get("Authorization", "")
    if header.lower().startswith("nettest "):
        return header.split(" ", 1)[1].strip()
    return ""


def require_listed_firm(request, firm_id):
    if firm_id in (None, "", 0, "0"):
        ensure_firm(request.user, None)
        return None
    try:
        pk = int(firm_id)
    except (TypeError, ValueError):
        ensure_firm(request.user, None)
        return None
    ensure_firm(request.user, pk)
    return get_object_or_404(models.firm, pk=pk)


class ProfileView(APIView):
    def get(self, request, firm_id):
        firm = require_listed_firm(request, firm_id)
        return Response(profile_data(firm, profile_for_firm(firm)))

    def put(self, request, firm_id):
        firm = require_listed_firm(request, firm_id)
        ping_host, ping_error = clean_host(request.data.get("ping_host"), "Ping 服务器")
        tracert_host, tracert_error = clean_host(request.data.get("tracert_host"), "Tracert 服务器")
        shares, share_errors = clean_shares(request.data.get("shares"))
        errors = {}
        if ping_error:
            errors["ping_host"] = ping_error
        if tracert_error:
            errors["tracert_host"] = tracert_error
        if share_errors:
            errors.update(share_errors)
        if errors:
            return Response(errors, status=400)
        profile = save_profile(firm, ping_host, tracert_host, shares)
        return Response(profile_data(firm, profile))


def filter_by_firm(queryset, firm_value):
    if firm_value in (None, ""):
        return queryset
    if firm_value in (0, "0"):
        return queryset.filter(firm__isnull=True)
    return queryset.filter(firm_id=firm_value)


class PassListView(APIView):
    def get(self, request):
        firm_value = request.query_params.get("firm")
        if firm_value not in (None, ""):
            require_listed_firm(request, firm_value)
        queryset = models.NetworkTestPass.objects.select_related("firm").filter(expires_at__gt=timezone.now())
        queryset = limit_by_firm(queryset, request.user)
        queryset = filter_by_firm(queryset, firm_value)
        return Response([pass_data(item) for item in queryset.order_by("-created_at", "-id")[:20]])

    def post(self, request):
        firm = require_listed_firm(request, request.data.get("firm"))
        profile = profile_for_firm(firm)
        if profile is None or not profile.ping_host or not profile.tracert_host:
            return Response({"detail": "请先保存 Ping 服务器和 Tracert 服务器"}, status=400)
        server_base, base_error = clean_server_base(request.data.get("server_base"))
        if base_error:
            return Response({"server_base": base_error}, status=400)
        item = models.NetworkTestPass.objects.create(
            firm=firm,
            token=secrets.token_urlsafe(32),
            server_base=server_base,
            created_by=request.user if request.user.is_authenticated else None,
            expires_at=timezone.now() + timedelta(hours=PASS_HOURS),
        )
        return Response(pass_data(item), status=201)


class RunListView(APIView):
    def get(self, request):
        firm_value = request.query_params.get("firm")
        if firm_value not in (None, ""):
            require_listed_firm(request, firm_value)
        queryset = models.NetworkTestRun.objects.select_related("firm").prefetch_related("records")
        queryset = limit_by_firm(queryset, request.user)
        queryset = filter_by_firm(queryset, firm_value)
        runs = list(queryset.order_by("-received_at", "-id")[:50])
        matched = computers_by_hostname([item.hostname for item in runs])
        return Response([run_data(item, matched) for item in runs])


class ClientConfigView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def get(self, request):
        item = active_pass(token_from_header(request))
        if item is None:
            return Response({"detail": "测试口令已过期或不存在"}, status=401)
        profile = profile_for_firm(item.firm)
        if profile is None:
            return Response({"detail": "还没有网络测试配置"}, status=400)
        return Response({
            "firm_name": item.firm.name if item.firm_id else "未归属公司",
            "firm_code": item.firm.code if item.firm_id else "",
            "expires_at": item.expires_at,
            "ping_host": profile.ping_host,
            "tracert_host": profile.tracert_host,
            "shares": profile.shares,
        })


class ClientResultView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def post(self, request):
        item = active_pass(token_from_header(request))
        if item is None:
            return Response({"detail": "测试口令已过期或不存在"}, status=401)
        parsed, errors = parse_result_body(request.data)
        if errors:
            return Response(errors, status=400)
        hostname, windows_user, tested_at, cleaned = parsed
        return Response(run_data(save_run(item.firm, item, hostname, windows_user, tested_at, cleaned)), status=201)


class AgentConfigView(APIView):
    def get(self, request):
        firm, error = firm_from_code(request.query_params.get("company_code"))
        if error:
            return error
        ensure_firm(request.user, firm.id)
        profile = profile_for_firm(firm)
        if profile is None or not profile.ping_host or not profile.tracert_host:
            return Response({"detail": "请先在网页上保存这家公司的 Ping 服务器和 Tracert 服务器"}, status=400)
        return Response({
            "firm_name": firm.name,
            "firm_code": firm.code,
            "ping_host": profile.ping_host,
            "tracert_host": profile.tracert_host,
            "shares": profile.shares,
        })


class AgentResultView(APIView):
    def post(self, request):
        firm, error = firm_from_code(request.data.get("company_code"))
        if error:
            return error
        ensure_firm(request.user, firm.id)
        parsed, errors = parse_result_body(request.data)
        if errors:
            return Response(errors, status=400)
        hostname, windows_user, tested_at, cleaned = parsed
        return Response(run_data(save_run(firm, None, hostname, windows_user, tested_at, cleaned)), status=201)


def parse_result_body(data):
    hostname = data.get("hostname")
    windows_user = data.get("windows_user")
    errors = {}
    if not isinstance(hostname, str) or not hostname.strip() or len(hostname.strip()) > 64:
        errors["hostname"] = "请填写计算机名"
    if not isinstance(windows_user, str) or not windows_user.strip() or len(windows_user.strip()) > 128:
        errors["windows_user"] = "请填写当前用户"
    tested_at = parse_datetime(str(data.get("tested_at") or ""))
    if tested_at is None:
        errors["tested_at"] = "测试时间格式不正确"
    elif timezone.is_naive(tested_at):
        tested_at = timezone.make_aware(tested_at, timezone.get_current_timezone())
    cleaned, record_error = clean_records(data.get("records"))
    if record_error:
        errors["records"] = record_error
    if errors:
        return None, errors
    return (hostname.strip(), windows_user.strip(), tested_at, cleaned), None


def save_run(firm, token_pass, hostname, windows_user, tested_at, cleaned):
    run = models.NetworkTestRun.objects.create(
        firm=firm,
        token_pass=token_pass,
        hostname=hostname,
        windows_user=windows_user,
        tested_at=tested_at,
    )
    models.NetworkTestRecord.objects.bulk_create([
        models.NetworkTestRecord(run=run, **record) for record in cleaned
    ])
    return models.NetworkTestRun.objects.select_related("firm").prefetch_related("records").get(pk=run.pk)


def clean_records(value):
    if not isinstance(value, list) or not value:
        return None, "请至少上传一条测试记录"
    if len(value) > 40:
        return None, "一次测试最多上传 40 条记录"
    cleaned = []
    for index, item in enumerate(value, start=1):
        if not isinstance(item, dict):
            return None, f"第 {index} 条记录格式不正确"
        kind = item.get("kind")
        if kind not in KIND_LABELS:
            return None, f"第 {index} 条记录类型不正确"
        title = item.get("title")
        if not isinstance(title, str) or not title.strip() or len(title.strip()) > 160:
            return None, f"第 {index} 条记录缺少项目名称"
        summary = item.get("summary") if isinstance(item.get("summary"), str) else ""
        summary = summary.strip()[:500]
        ok = item.get("ok")
        if ok is not None and not isinstance(ok, bool):
            return None, f"第 {index} 条记录的成功状态不正确"
        detail = item.get("detail") if isinstance(item.get("detail"), dict) else {}
        encoded = json.dumps(detail, ensure_ascii=False)
        if len(encoded) > 20000:
            return None, f"第 {index} 条记录内容过长"
        cleaned.append({
            "kind": kind,
            "title": title.strip(),
            "ok": ok,
            "summary": summary,
            "detail": json.loads(encoded),
        })
    return cleaned, None


def stamp_client_exe(template, server, token):
    config = json.dumps({"server": server, "token": token}, ensure_ascii=False).encode("utf-8")
    if len(config) >= SLOT_PAYLOAD:
        return None
    start = 0
    found = False
    blob = bytearray(template)
    while True:
        index = blob.find(SLOT_MAGIC, start)
        if index < 0:
            break
        payload_at = index + len(SLOT_MAGIC)
        if payload_at + SLOT_PAYLOAD > len(blob):
            break
        blob[payload_at:payload_at + SLOT_PAYLOAD] = config + bytes(SLOT_PAYLOAD - len(config))
        found = True
        start = payload_at + SLOT_PAYLOAD
    if not found:
        return None
    return bytes(blob)


class ClientDownloadView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def get(self, request, token):
        item = active_pass(token)
        if item is None:
            return Response({"detail": "测试口令已过期或不存在"}, status=401)
        exe = settings.NETTEST_CLIENT_EXE
        if not exe.is_file():
            return Response({"detail": "测试程序还没有打包"}, status=503)
        stamped = stamp_client_exe(exe.read_bytes(), item.server_base, item.token)
        if stamped is None:
            return Response({"detail": "测试程序还没有预留配置位置"}, status=503)
        buffer = io.BytesIO()
        with zipfile.ZipFile(buffer, "w", compression=zipfile.ZIP_STORED) as archive:
            archive.writestr("网络测试.exe", stamped)
        response = HttpResponse(buffer.getvalue(), content_type="application/zip")
        response["Content-Disposition"] = f"attachment; filename*=UTF-8''{quote('网络测试.zip')}"
        response["Cache-Control"] = "no-store"
        return response
