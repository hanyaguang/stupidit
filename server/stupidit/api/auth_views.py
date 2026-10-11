import os

from django.contrib.auth import authenticate
from django.contrib.auth.password_validation import validate_password
from django.core.exceptions import ValidationError
from rest_framework.authentication import TokenAuthentication
from rest_framework.authtoken.models import Token
from rest_framework.exceptions import AuthenticationFailed
from rest_framework.permissions import AllowAny
from rest_framework.response import Response
from rest_framework.views import APIView

ADMIN_COOKIE = "stupidit_token"
COOKIE_DOMAIN = os.environ.get("STUPIDIT_COOKIE_DOMAIN", "").strip().lower().lstrip(".")


def share_cookie(request):
    if not COOKIE_DOMAIN:
        return False
    host = request.get_host().split(":")[0].lower()
    return host == COOKIE_DOMAIN or host.endswith("." + COOKIE_DOMAIN)


def apply_admin_cookie(response, request, user):
    if not share_cookie(request):
        return response
    if user.is_staff or user.is_superuser:
        token, _ = Token.objects.get_or_create(user=user)
        response.set_cookie(
            ADMIN_COOKIE,
            token.key,
            max_age=60 * 60 * 24 * 30,
            httponly=True,
            secure=True,
            samesite="Lax",
            domain="." + COOKIE_DOMAIN,
            path="/",
        )
    else:
        clear_admin_cookie(response, request)
    return response


def clear_admin_cookie(response, request):
    if not share_cookie(request):
        response.delete_cookie(ADMIN_COOKIE, path="/")
        return response
    response.delete_cookie(ADMIN_COOKIE, path="/", domain="." + COOKIE_DOMAIN, samesite="Lax")
    return response


class CookieTokenAuthentication(TokenAuthentication):
    def authenticate(self, request):
        header = super().authenticate(request)
        if header is not None:
            return header
        raw = request.COOKIES.get(ADMIN_COOKIE)
        if not raw:
            return None
        try:
            return self.authenticate_credentials(raw)
        except AuthenticationFailed:
            return None


class LoginView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def post(self, request):
        username = str(request.data.get("username") or "").strip()
        password = request.data.get("password") or ""
        user = authenticate(request, username=username, password=password)
        if user is None or not user.is_active:
            return Response({"detail": "用户名或密码错误"}, status=400)
        token, _ = Token.objects.get_or_create(user=user)
        response = Response({"token": token.key, "username": user.get_username()})
        return apply_admin_cookie(response, request, user)


class LogoutView(APIView):
    def post(self, request):
        Token.objects.filter(user=request.user).delete()
        response = Response(status=204)
        return clear_admin_cookie(response, request)


class MeView(APIView):
    def get(self, request):
        user = request.user
        response = Response({
            "username": user.get_username(),
            "staff": bool(user.is_staff or user.is_superuser),
        })
        return apply_admin_cookie(response, request, request.user)


class PasswordChangeView(APIView):
    def post(self, request):
        old_password = request.data.get("old_password")
        new_password = request.data.get("new_password")
        confirm_password = request.data.get("confirm_password")
        if not isinstance(old_password, str) or not old_password:
            return Response({"old_password": "请输入当前密码"}, status=400)
        if not isinstance(new_password, str) or not new_password:
            return Response({"new_password": "请输入新密码"}, status=400)
        if not isinstance(confirm_password, str) or new_password != confirm_password:
            return Response({"confirm_password": "两次输入的新密码不一致"}, status=400)
        user = request.user
        if not user.check_password(old_password):
            return Response({"old_password": "当前密码不正确"}, status=400)
        if new_password == old_password:
            return Response({"new_password": "新密码不能与当前密码相同"}, status=400)
        try:
            validate_password(new_password, user)
        except ValidationError as exc:
            return Response({"new_password": exc.messages}, status=400)
        user.set_password(new_password)
        user.save(update_fields=["password"])
        return Response({"detail": "密码已更新"})
