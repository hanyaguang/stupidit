from django.db.models import Q
from rest_framework.exceptions import PermissionDenied

from api import models


def sees_all(user):
    if not getattr(user, "is_authenticated", False):
        return False
    if user.is_staff or user.is_superuser:
        return True
    return not models.AccountAccess.objects.filter(user=user).exists()


def allowed_firm_ids(user):
    if sees_all(user):
        return None
    access = models.AccountAccess.objects.filter(user=user).first()
    if access is None:
        return None
    return list(access.firms.values_list("id", flat=True))


def limit_by_firm(queryset, user, field="firm_id"):
    ids = allowed_firm_ids(user)
    if ids is None:
        return queryset
    return queryset.filter(**{f"{field}__in": ids})


def limit_employees(queryset, user):
    ids = allowed_firm_ids(user)
    if ids is None:
        return queryset
    return queryset.filter(
        Q(companyoffice__firm_id__in=ids) | Q(companydepartment__firm_id__in=ids)
    ).distinct()


def limit_assignments(queryset, user):
    ids = allowed_firm_ids(user)
    if ids is None:
        return queryset
    outside = models.computers.objects.exclude(firm_id__in=ids)
    return queryset.exclude(hostname__in=outside)


def ensure_firm(user, firm_id):
    ids = allowed_firm_ids(user)
    if ids is None:
        return
    if firm_id not in set(ids):
        raise PermissionDenied("不能访问这家公司的主机")


def can_see_computer(user, computer):
    ids = allowed_firm_ids(user)
    if ids is None:
        return True
    return computer.firm_id in set(ids)
