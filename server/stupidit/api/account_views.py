from django.contrib.auth import get_user_model
from django.contrib.auth.password_validation import validate_password
from django.core.exceptions import ValidationError
from rest_framework.permissions import BasePermission
from rest_framework.response import Response
from rest_framework.views import APIView

from api import models


User = get_user_model()


class ManagerPermission(BasePermission):
    def has_permission(self, request, view):
        user = request.user
        return bool(user and user.is_authenticated and (user.is_staff or user.is_superuser))


def firm_rows(access):
    if access is None:
        return []
    return [
        {"id": firm.id, "name": firm.name, "code": firm.code}
        for firm in access.firms.all().order_by("id")
    ]


def account_data(user):
    access = getattr(user, "access", None)
    staff = bool(user.is_staff or user.is_superuser)
    return {
        "id": user.id,
        "username": user.username,
        "staff": staff,
        "sees_all": staff or access is None,
        "firms": firm_rows(access),
    }


def read_firms(data):
    raw = data.get("firms")
    if not isinstance(raw, list) or not raw:
        return None, {"firms": "请至少选择一家公司"}
    ids = []
    for item in raw:
        try:
            ids.append(int(item))
        except (TypeError, ValueError):
            return None, {"firms": "请选择公司"}
    ids = list(dict.fromkeys(ids))
    found = list(models.firm.objects.filter(id__in=ids).order_by("id"))
    if len(found) != len(ids):
        return None, {"firms": "请选择公司"}
    return found, None


def read_password(value, username, required):
    if value in (None, ""):
        if required:
            return None, {"password": "请填写密码"}
        return None, None
    if not isinstance(value, str):
        return None, {"password": "请填写密码"}
    try:
        validate_password(value, User(username=username))
    except ValidationError as exc:
        return None, {"password": exc.messages[0] if exc.messages else "密码不符合要求"}
    return value, None


class AccountListView(APIView):
    permission_classes = [ManagerPermission]

    def get(self, request):
        users = User.objects.select_related("access").prefetch_related("access__firms").order_by("id")
        return Response([account_data(user) for user in users])

    def post(self, request):
        username = request.data.get("username")
        if not isinstance(username, str) or not username.strip():
            return Response({"username": "请填写用户名"}, status=400)
        username = username.strip()
        if len(username) > 150:
            return Response({"username": "用户名不能超过 150 个字符"}, status=400)
        if User.objects.filter(username=username).exists():
            return Response({"username": "这个用户名已存在"}, status=400)
        password, error = read_password(request.data.get("password"), username, required=True)
        if error:
            return Response(error, status=400)
        confirm = request.data.get("confirm")
        if confirm != password:
            return Response({"confirm": "两次输入的密码不一致"}, status=400)
        firms, error = read_firms(request.data)
        if error:
            return Response(error, status=400)
        user = User.objects.create_user(username=username, password=password)
        access = models.AccountAccess.objects.create(user=user)
        access.firms.set(firms)
        user = User.objects.select_related("access").prefetch_related("access__firms").get(pk=user.pk)
        return Response(account_data(user), status=201)


class AccountDetailView(APIView):
    permission_classes = [ManagerPermission]

    def get_user(self, pk):
        return User.objects.select_related("access").prefetch_related("access__firms").filter(pk=pk).first()

    def patch(self, request, pk):
        user = self.get_user(pk)
        if user is None:
            return Response({"detail": "账号不存在"}, status=404)
        if user.is_staff or user.is_superuser:
            return Response({"detail": "不能修改管理员账号"}, status=400)
        firms, error = read_firms(request.data)
        if error:
            return Response(error, status=400)
        password, error = read_password(request.data.get("password"), user.username, required=False)
        if error:
            return Response(error, status=400)
        if password:
            confirm = request.data.get("confirm")
            if confirm != password:
                return Response({"confirm": "两次输入的密码不一致"}, status=400)
            user.set_password(password)
            user.save(update_fields=["password"])
        access = getattr(user, "access", None)
        if access is None:
            access = models.AccountAccess.objects.create(user=user)
        access.firms.set(firms)
        user = self.get_user(pk)
        return Response(account_data(user))

    def delete(self, request, pk):
        user = self.get_user(pk)
        if user is None:
            return Response({"detail": "账号不存在"}, status=404)
        if user.pk == request.user.pk:
            return Response({"detail": "不能删除当前登录的账号"}, status=400)
        if user.is_superuser or user.is_staff:
            return Response({"detail": "不能删除管理员账号"}, status=400)
        user.delete()
        return Response(status=204)
