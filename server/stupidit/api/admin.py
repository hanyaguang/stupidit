from django.contrib import admin

from api import models

admin.site.site_header = "信息系统"
admin.site.site_title = "信息系统"
admin.site.index_title = "资产管理"


@admin.register(models.firm)
class FirmAdmin(admin.ModelAdmin):
    list_display = ("name", "code")
    search_fields = ("name", "code")


@admin.register(models.company)
class CompanyAdmin(admin.ModelAdmin):
    list_display = ("firm", "companyoffice", "companydepartment")
    search_fields = ("firm__name", "firm__code", "companyoffice", "companydepartment")
    autocomplete_fields = ("firm",)


@admin.register(models.employee)
class EmployeeAdmin(admin.ModelAdmin):
    list_display = ("username", "onboarddate", "offboarddate")
    search_fields = ("username",)
    filter_horizontal = ("companyoffice", "companydepartment")


@admin.register(models.RemoteSession)
class RemoteSessionAdmin(admin.ModelAdmin):
    list_display = ("computer", "requester_name", "state", "created_at", "ended_at")
    list_filter = ("state",)
    search_fields = ("requester_name", "computer__hostname", "computer__sn")


@admin.register(models.computers)
class ComputersAdmin(admin.ModelAdmin):
    list_display = ("hostname", "presence_label", "firm", "sn", "ip", "computerusernames", "username", "model", "last_seen", "purchasedate", "scrapdate")

    @admin.display(description="在线")
    def presence_label(self, obj):
        return {"online": "在线", "offline": "离线", "unknown": "未上报"}.get(obj.presence(), "未上报")
    search_fields = ("hostname", "sn", "ip", "computerusernames", "model", "remark", "username__username", "firm__name", "firm__code")
    list_filter = ("firm", "scrapdate", "purchasedate")
    autocomplete_fields = ("username", "firm")


@admin.register(models.NetworkTestProfile)
class NetworkTestProfileAdmin(admin.ModelAdmin):
    list_display = ("firm", "ping_host", "tracert_host")
    search_fields = ("firm__name", "firm__code", "ping_host", "tracert_host")
    autocomplete_fields = ("firm",)


@admin.register(models.NetworkTestPass)
class NetworkTestPassAdmin(admin.ModelAdmin):
    list_display = ("firm", "created_at", "expires_at", "created_by")
    search_fields = ("firm__name", "firm__code")
    autocomplete_fields = ("firm",)
    readonly_fields = ("token", "server_base", "created_at", "expires_at")


@admin.register(models.NetworkTestRun)
class NetworkTestRunAdmin(admin.ModelAdmin):
    list_display = ("hostname", "windows_user", "firm", "tested_at", "received_at")
    search_fields = ("hostname", "windows_user", "firm__name")
    autocomplete_fields = ("firm",)


@admin.register(models.AccountAccess)
class AccountAccessAdmin(admin.ModelAdmin):
    list_display = ("user",)
    search_fields = ("user__username",)
    filter_horizontal = ("firms",)
    autocomplete_fields = ("user",)


@admin.register(models.userTocomputer)
class AssignmentAdmin(admin.ModelAdmin):
    list_display = ("id", "assigndate", "unassighdate")
    filter_horizontal = ("hostname", "username")
