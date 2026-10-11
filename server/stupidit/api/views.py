from django.db.models import ProtectedError
from rest_framework import viewsets
from rest_framework.exceptions import PermissionDenied
from rest_framework.response import Response

from api import models
from api.access import ensure_firm, limit_assignments, limit_by_firm, limit_employees, sees_all
from api.serializers import (
    AssignmentSerializer,
    CompanySerializer,
    ComputersSerializer,
    EmployeeSerializer,
    FirmSerializer,
)


def sync_current_owner(assignment, previous_computer_ids=None):
    """一名员工的未交回分配，会写回电脑当前使用者。"""
    employees = list(assignment.username.all())
    computers = list(assignment.hostname.all())
    current_ids = {computer.id for computer in computers}
    if len(employees) != 1:
        return

    employee = employees[0]
    returned = assignment.unassighdate is not None
    for computer in computers:
        if returned:
            if computer.username_id == employee.id:
                computer.username = None
                computer.save(update_fields=["username"])
        elif computer.username_id != employee.id:
            computer.username = employee
            computer.save(update_fields=["username"])

    if previous_computer_ids and not returned:
        removed = models.computers.objects.filter(id__in=previous_computer_ids).exclude(id__in=current_ids)
        for computer in removed:
            if computer.username_id == employee.id:
                computer.username = None
                computer.save(update_fields=["username"])


def require_scope(user):
    if not sees_all(user):
        raise PermissionDenied("不能修改公司")


def firm_on(serializer):
    if "firm" in serializer.validated_data:
        firm = serializer.validated_data.get("firm")
        return firm.id if firm is not None else None
    if serializer.instance is not None:
        return serializer.instance.firm_id
    return None


class FirmViewSet(viewsets.ModelViewSet):
    queryset = models.firm.objects.order_by("name", "id")
    serializer_class = FirmSerializer

    def get_queryset(self):
        return limit_by_firm(super().get_queryset(), self.request.user, field="id")

    def perform_create(self, serializer):
        require_scope(self.request.user)
        serializer.save()

    def perform_update(self, serializer):
        require_scope(self.request.user)
        serializer.save()

    def destroy(self, request, *args, **kwargs):
        require_scope(request.user)
        try:
            return super().destroy(request, *args, **kwargs)
        except ProtectedError:
            return Response({"detail": "还有办公室、部门、电脑或网络测试属于这家公司，不能删除"}, status=400)


class ComputersViewSet(viewsets.ModelViewSet):
    queryset = models.computers.objects.select_related("username", "firm").order_by("hostname", "id")
    serializer_class = ComputersSerializer

    def get_queryset(self):
        queryset = limit_by_firm(super().get_queryset(), self.request.user)
        firm = self.request.query_params.get("firm")
        if firm:
            queryset = queryset.filter(firm_id=firm)
        return queryset

    def perform_create(self, serializer):
        ensure_firm(self.request.user, firm_on(serializer) if "firm" in serializer.validated_data else None)
        serializer.save()

    def perform_update(self, serializer):
        if "firm" in serializer.validated_data or not sees_all(self.request.user):
            ensure_firm(self.request.user, firm_on(serializer))
        serializer.save()


class EmployeeViewSet(viewsets.ModelViewSet):
    queryset = models.employee.objects.prefetch_related(
        "companyoffice__firm",
        "companydepartment__firm",
    ).order_by("username", "id")
    serializer_class = EmployeeSerializer

    def get_queryset(self):
        return limit_employees(super().get_queryset(), self.request.user)

    def _check_orgs(self, serializer):
        for field in ("companyoffice", "companydepartment"):
            if field not in serializer.validated_data:
                continue
            for org in serializer.validated_data[field]:
                ensure_firm(self.request.user, org.firm_id)

    def perform_create(self, serializer):
        self._check_orgs(serializer)
        serializer.save()

    def perform_update(self, serializer):
        self._check_orgs(serializer)
        serializer.save()


class CompanyViewSet(viewsets.ModelViewSet):
    queryset = models.company.objects.select_related("firm").order_by("companyname", "companyoffice", "companydepartment", "id")
    serializer_class = CompanySerializer

    def get_queryset(self):
        return limit_by_firm(super().get_queryset(), self.request.user)

    def perform_create(self, serializer):
        ensure_firm(self.request.user, firm_on(serializer))
        serializer.save()

    def perform_update(self, serializer):
        ensure_firm(self.request.user, firm_on(serializer))
        serializer.save()


class AssignmentViewSet(viewsets.ModelViewSet):
    queryset = models.userTocomputer.objects.prefetch_related("hostname", "username").order_by("-assigndate", "-id")
    serializer_class = AssignmentSerializer

    def get_queryset(self):
        return limit_assignments(super().get_queryset(), self.request.user)

    def _check_hosts(self, serializer):
        if "hostname" not in serializer.validated_data:
            return
        for computer in serializer.validated_data["hostname"]:
            ensure_firm(self.request.user, computer.firm_id)

    def perform_create(self, serializer):
        self._check_hosts(serializer)
        sync_current_owner(serializer.save())

    def perform_update(self, serializer):
        self._check_hosts(serializer)
        previous_ids = list(serializer.instance.hostname.values_list("id", flat=True))
        sync_current_owner(serializer.save(), previous_ids)

    def perform_destroy(self, instance):
        computer_ids = list(instance.hostname.values_list("id", flat=True))
        employees = list(instance.username.all())
        returned = instance.unassighdate is not None
        instance.delete()
        if returned or len(employees) != 1:
            return
        employee = employees[0]
        for computer in models.computers.objects.filter(id__in=computer_ids, username=employee):
            computer.username = None
            computer.save(update_fields=["username"])
