from django.shortcuts import render
from rest_framework.permissions import AllowAny
from rest_framework.response import Response
from rest_framework.views import APIView

from api.auth_views import CookieTokenAuthentication

from api.agent_views import (
    MACOS_NAME,
    SETUP_NAME,
    describe_setup,
    latest_macos_setup,
    latest_setup,
    replace_setup,
)


def is_admin(user):
    return bool(user and user.is_authenticated and (user.is_staff or user.is_superuser))


class DownloadPageView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def get(self, request):
        return render(request, "download_page.html")


class PrivacyPageView(APIView):
    authentication_classes = []
    permission_classes = [AllowAny]

    def get(self, request):
        return render(request, "privacy_page.html")


class DownloadInfoView(APIView):
    authentication_classes = [CookieTokenAuthentication]
    permission_classes = [AllowAny]

    def get(self, request):
        return Response({
            "admin": is_admin(request.user),
            "windows": describe_setup(latest_setup(), SETUP_NAME),
            "macos": describe_setup(latest_macos_setup(), MACOS_NAME),
        })


class SetupUploadView(APIView):
    authentication_classes = [CookieTokenAuthentication]
    def post(self, request, platform):
        if not is_admin(request.user):
            return Response({"detail": "需要管理员账号"}, status=403)
        upload = request.FILES.get("file")
        if upload is None:
            return Response({"detail": "请选择安装包"}, status=400)
        saved, error = replace_setup(platform, upload, request.data.get("version"))
        if error:
            return Response({"detail": error}, status=400)
        pattern = SETUP_NAME if platform == "windows" else MACOS_NAME
        return Response(describe_setup(saved, pattern))
