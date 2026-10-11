from rest_framework.response import Response
from rest_framework.views import APIView

from api import models
from api.access import limit_by_firm, limit_employees
from api.nettest_views import computers_by_hostname, run_data


def parse_page(request):
    try:
        page = max(1, int(request.query_params.get("page") or 1))
    except (TypeError, ValueError):
        page = 1
    try:
        page_size = int(request.query_params.get("page_size") or 100)
    except (TypeError, ValueError):
        page_size = 100
    page_size = min(max(page_size, 1), 200)
    return page, page_size


def paged(request, queryset, serialize):
    page, page_size = parse_page(request)
    total = queryset.count()
    start = (page - 1) * page_size
    items = list(queryset[start : start + page_size])
    return Response(
        {
            "count": total,
            "page": page,
            "page_size": page_size,
            "results": [serialize(item) for item in items],
        }
    )


def firm_data(item):
    return {"id": item.id, "name": item.name, "code": item.code}


def employee_data(item):
    firms = {}
    for org in list(item.companyoffice.all()) + list(item.companydepartment.all()):
        if org.firm_id and org.firm:
            firms[org.firm_id] = org.firm.name
    return {
        "id": item.id,
        "username": item.username,
        "onboarddate": item.onboarddate,
        "offboarddate": item.offboarddate,
        "firm_ids": list(firms.keys()),
        "firm_names": list(firms.values()),
    }


def computer_data(item):
    return {
        "id": item.id,
        "hostname": item.hostname,
        "ip": item.ip,
        "computerusernames": item.computerusernames,
        "username": item.username_id,
        "owner_name": item.username.username if item.username_id and item.username else "",
        "firm": item.firm_id,
        "firm_name": item.firm.name if item.firm_id and item.firm else "",
        "firm_code": item.firm.code if item.firm_id and item.firm else "",
        "cpu": item.cpu,
        "ram": item.ram,
        "graphiccard": item.graphiccard,
        "motherboard": item.motherboard,
        "model": item.model,
        "sn": item.sn,
        "purchasedate": item.purchasedate,
        "scrapdate": item.scrapdate,
        "remark": item.remark,
        "last_seen": item.last_seen,
        "report_interval": item.report_interval,
    }


def sync_run_data(item, matched):
    data = run_data(item, matched)
    computer = matched.get((item.hostname or "").casefold())
    data["computer_id"] = computer.id if computer else None
    data["firm"] = item.firm_id
    return data


class SyncFirmListView(APIView):
    def get(self, request):
        queryset = limit_by_firm(models.firm.objects.all(), request.user, field="id").order_by("id")
        return paged(request, queryset, firm_data)


class SyncEmployeeListView(APIView):
    def get(self, request):
        queryset = (
            models.employee.objects.prefetch_related(
                "companyoffice__firm",
                "companydepartment__firm",
            )
            .all()
            .order_by("id")
        )
        queryset = limit_employees(queryset, request.user)
        return paged(request, queryset, employee_data)


class SyncComputerListView(APIView):
    def get(self, request):
        queryset = limit_by_firm(models.computers.objects.select_related("username", "firm").all(), request.user).order_by("id")
        return paged(request, queryset, computer_data)


class SyncNetworkTestRunListView(APIView):
    def get(self, request):
        page, page_size = parse_page(request)
        queryset = limit_by_firm(
            models.NetworkTestRun.objects.select_related("firm").prefetch_related("records"),
            request.user,
        ).order_by("id")
        total = queryset.count()
        start = (page - 1) * page_size
        runs = list(queryset[start : start + page_size])
        matched = computers_by_hostname([item.hostname for item in runs])
        return Response(
            {
                "count": total,
                "page": page,
                "page_size": page_size,
                "results": [sync_run_data(item, matched) for item in runs],
            }
        )
