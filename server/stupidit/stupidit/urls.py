from django.contrib import admin
from django.urls import include, path
from rest_framework.routers import DefaultRouter

from api import account_views, agent_views, auth_views, download_views, nettest_views, remote_files, remote_views, sync_views, views

router = DefaultRouter()
router.register("computers", views.ComputersViewSet, basename="computers")
router.register("employees", views.EmployeeViewSet, basename="employees")
router.register("firms", views.FirmViewSet, basename="firms")
router.register("companies", views.CompanyViewSet, basename="companies")
router.register("assignments", views.AssignmentViewSet, basename="assignments")

urlpatterns = [
    path("admin/", admin.site.urls),
    path("api/auth/login/", auth_views.LoginView.as_view()),
    path("api/auth/logout/", auth_views.LogoutView.as_view()),
    path("api/auth/me/", auth_views.MeView.as_view()),
    path("api/auth/password/", auth_views.PasswordChangeView.as_view()),
    path("api/accounts/", account_views.AccountListView.as_view()),
    path("api/accounts/<int:pk>/", account_views.AccountDetailView.as_view()),
    path("api/agent/report/", agent_views.AgentReportView.as_view()),
    path("api/remote/sessions/", remote_views.RemoteSessionListView.as_view()),
    path("api/remote/sessions/<int:session_id>/", remote_views.RemoteSessionDetailView.as_view()),
    path("api/remote/sessions/<int:session_id>/end/", remote_views.RemoteSessionEndView.as_view()),
    path("api/remote/sessions/<int:session_id>/transfers/", remote_files.TransferListView.as_view()),
    path("api/remote/sessions/<int:session_id>/transfers/<int:transfer_id>/", remote_files.TransferDetailView.as_view()),
    path("api/remote/sessions/<int:session_id>/transfers/<int:transfer_id>/download/", remote_files.TransferDownloadView.as_view()),
    path("api/remote/agent/transfers/<int:transfer_id>/", remote_files.AgentTransferView.as_view()),
    path("api/remote/agent/transfers/<int:transfer_id>/content/", remote_files.AgentTransferContentView.as_view()),
    path("api/remote/agent/transfers/<int:transfer_id>/result/", remote_files.AgentTransferResultView.as_view()),
    path("api/remote/sessions/<int:session_id>/stream-auth/", remote_views.RemoteStreamAuthView.as_view()),
    path("api/remote/sessions/<int:session_id>/finish/", remote_views.RemoteSessionFinishView.as_view()),
    path("api/remote/offers/", remote_views.RemoteOfferListView.as_view()),
    path("api/remote/offers/<int:session_id>/<str:decision>/", remote_views.RemoteOfferDecisionView.as_view()),
    path("api/agent/update/", agent_views.AgentUpdateView.as_view()),
    path("api/agent/update/download/", agent_views.AgentUpdateDownloadView.as_view()),
    path("download/", download_views.DownloadPageView.as_view()),
    path("privacy/", download_views.PrivacyPageView.as_view()),
    path("download/info/", download_views.DownloadInfoView.as_view()),
    path("download/<str:platform>/upload/", download_views.SetupUploadView.as_view()),
    path("download/<str:platform>/", agent_views.PublicDownloadView.as_view()),
    path("api/nettest/profiles/<int:firm_id>/", nettest_views.ProfileView.as_view()),
    path("api/nettest/passes/", nettest_views.PassListView.as_view()),
    path("api/nettest/runs/", nettest_views.RunListView.as_view()),
    path("api/nettest/client/config/", nettest_views.ClientConfigView.as_view()),
    path("api/nettest/client/results/", nettest_views.ClientResultView.as_view()),
    path("api/nettest/agent/config/", nettest_views.AgentConfigView.as_view()),
    path("api/nettest/agent/results/", nettest_views.AgentResultView.as_view()),
    path("api/nettest/download/<str:token>/", nettest_views.ClientDownloadView.as_view()),
    path("api/sync/firms/", sync_views.SyncFirmListView.as_view()),
    path("api/sync/employees/", sync_views.SyncEmployeeListView.as_view()),
    path("api/sync/computers/", sync_views.SyncComputerListView.as_view()),
    path("api/sync/nettest-runs/", sync_views.SyncNetworkTestRunListView.as_view()),
    path("api/", include(router.urls)),
]
