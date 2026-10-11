from datetime import timedelta

from django.conf import settings
from django.db import transaction
from django.shortcuts import get_object_or_404
from django.utils import timezone
from rest_framework.permissions import AllowAny
from rest_framework.response import Response
from rest_framework.views import APIView

from api import models
from api.access import can_see_computer
from api.remote_files import discard_session_files

OPEN_STATES = ("pending", "accepted", "active")
PENDING_SECONDS = 180


def device_key(request):
    key = request.headers.get("X-Device-Key", "")
    key = key.strip()
    if not key or len(key) > 64:
        return ""
    return key


def bind_device_key(computer, key):
    if key and not computer.device_key:
        computer.device_key = key


def session_payload(item):
    item.expire_if_needed()
    return {
        "id": item.id,
        "state": item.state,
        "computer": item.computer_id,
        "hostname": item.computer.hostname,
        "requester_name": item.requester_name,
    }


class RemoteSessionListView(APIView):
    def post(self, request):
        computer_id = request.data.get("computer")
        try:
            computer_id = int(computer_id)
        except (TypeError, ValueError):
            return Response({"computer": "请选择电脑"}, status=400)
        now = timezone.now()
        with transaction.atomic():
            computer = models.computers.objects.select_for_update().filter(pk=computer_id).first()
            if computer is None or not can_see_computer(request.user, computer):
                return Response({"computer": "电脑不存在"}, status=400)
            if not computer.remote_ready(now):
                return Response({"detail": "这台电脑的客户端还没有连上远程控制"}, status=409)
            busy = computer.remote_sessions.select_for_update().filter(state__in=OPEN_STATES)
            for item in busy:
                item.expire_if_needed(now)
            if computer.remote_sessions.filter(state__in=("pending", "accepted", "active")).exists():
                return Response({"detail": "这台电脑已经有一个远程控制会话"}, status=409)
            session = models.RemoteSession.objects.create(
                computer=computer,
                requester=request.user,
                requester_name=request.user.get_username(),
                state="pending",
                expires_at=now + timedelta(seconds=PENDING_SECONDS),
            )
        return Response(session_payload(session), status=201)


class RemoteSessionDetailView(APIView):
    def get(self, request, session_id):
        session = get_object_or_404(
            models.RemoteSession.objects.select_related("computer"),
            pk=session_id,
            requester=request.user,
        )
        return Response(session_payload(session))


class RemoteSessionEndView(APIView):
    def post(self, request, session_id):
        session = get_object_or_404(models.RemoteSession, pk=session_id, requester=request.user)
        if session.state in {"pending", "accepted", "active"}:
            discard_session_files(session)
            session.state = "ended"
            session.ended_at = timezone.now()
            session.save(update_fields=["state", "ended_at"])
        return Response(session_payload(session))


class RemoteOfferListView(APIView):
    def get(self, request):
        key = device_key(request)
        sn = (request.query_params.get("sn") or "").strip()
        if not key or not sn:
            return Response({"offers": []})
        computer = models.computers.objects.filter(sn__iexact=sn).order_by("id").first()
        if computer is None:
            return Response({"offers": []})
        if computer.device_key and computer.device_key != key:
            return Response({"offers": []})
        now = timezone.now()
        if not computer.device_key:
            computer.device_key = key
        computer.remote_seen = now
        computer.save(update_fields=["device_key", "remote_seen"])
        offers = []
        pending = computer.remote_sessions.filter(state="pending").order_by("id")
        for item in pending:
            if item.expire_if_needed(now):
                continue
            offers.append({
                "id": item.id,
                "requester_name": item.requester_name,
                "stream_url": f"{settings.REMOTE_AGENT_WS_BASE}/remote/agent/{item.id}",
            })
        return Response({"offers": offers})


class RemoteOfferDecisionView(APIView):
    def post(self, request, session_id, decision):
        key = device_key(request)
        if decision not in {"accept", "reject"} or not key:
            return Response({"detail": "无法处理这个远程请求"}, status=400)
        with transaction.atomic():
            session = (
                models.RemoteSession.objects.select_for_update()
                .select_related("computer")
                .filter(pk=session_id, computer__device_key=key)
                .first()
            )
            if session is None:
                return Response({"detail": "远程请求不存在"}, status=404)
            session.expire_if_needed()
            if session.state != "pending":
                return Response({"detail": "远程请求已经结束"}, status=409)
            session.state = "accepted" if decision == "accept" else "rejected"
            if decision == "reject":
                session.ended_at = timezone.now()
            session.save(update_fields=["state", "ended_at"])
        return Response({
            "id": session.id,
            "state": session.state,
            "stream_url": f"{settings.REMOTE_AGENT_WS_BASE}/remote/agent/{session.id}",
        })


class RemoteStreamAuthView(APIView):
    def get(self, request, session_id):
        role = request.query_params.get("role")
        session = get_object_or_404(models.RemoteSession.objects.select_related("computer"), pk=session_id)
        session.expire_if_needed()
        if role == "viewer":
            if session.requester_id != request.user.id or session.state not in {"accepted", "active"}:
                return Response({"detail": "不能查看这个会话"}, status=403)
            return Response({"ok": True})
        if role == "agent":
            key = device_key(request)
            if not key or session.computer.device_key != key or session.state not in {"accepted", "active"}:
                return Response({"detail": "不能接入这个会话"}, status=403)
            if session.state == "accepted":
                session.state = "active"
                session.save(update_fields=["state"])
            return Response({"ok": True})
        return Response({"detail": "角色不正确"}, status=400)


class RemoteSessionFinishView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def post(self, request, session_id):
        if request.META.get("REMOTE_ADDR") not in {"127.0.0.1", "::1"}:
            return Response({"detail": "只能由本机中转结束会话"}, status=403)
        session = get_object_or_404(models.RemoteSession, pk=session_id)
        if session.state in {"accepted", "active", "pending"}:
            discard_session_files(session)
            session.state = "ended"
            session.ended_at = timezone.now()
            session.save(update_fields=["state", "ended_at"])
        return Response({"ok": True})
