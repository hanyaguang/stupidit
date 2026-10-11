from datetime import timedelta

from django.conf import settings
from django.db import models
from django.utils import timezone


class firm(models.Model):
    name = models.CharField(verbose_name="公司名称", max_length=64)
    code = models.CharField(verbose_name="公司代码", max_length=32, unique=True, db_index=True)

    class Meta:
        verbose_name = "公司"
        verbose_name_plural = "公司"

    def __str__(self):
        return f"{self.name} ({self.code})"


class computers(models.Model):
    hostname = models.CharField(verbose_name="计算机名", max_length=64, db_index=True)
    ip = models.CharField(verbose_name="IP", max_length=64)
    computerusernames = models.CharField(verbose_name="用户名", max_length=128)
    username = models.ForeignKey(
        verbose_name="电脑使用者",
        to="employee",
        on_delete=models.SET_NULL,
        null=True,
        blank=True,
    )
    firm = models.ForeignKey(
        verbose_name="所属公司",
        to="firm",
        on_delete=models.PROTECT,
        null=True,
        blank=True,
        related_name="computers",
    )
    cpu = models.CharField(verbose_name="CPU", max_length=160)
    ram = models.CharField(verbose_name="内存", max_length=64)
    graphiccard = models.CharField(verbose_name="显卡", max_length=160)
    motherboard = models.CharField(verbose_name="主板", max_length=160)
    model = models.CharField(verbose_name="型号", max_length=160)
    sn = models.CharField(verbose_name="SN", max_length=128, blank=True, default="", db_index=True)
    purchasedate = models.DateField(verbose_name="购买日期", null=True, blank=True)
    scrapdate = models.DateField(verbose_name="报废日期", null=True, blank=True)
    remark = models.TextField(verbose_name="备注", blank=True, default="")
    last_seen = models.DateTimeField(verbose_name="最近更新", null=True, blank=True)
    report_interval = models.PositiveSmallIntegerField(verbose_name="上报间隔", null=True, blank=True)
    device_key = models.CharField(verbose_name="远程设备密钥", max_length=64, blank=True, default="")
    remote_seen = models.DateTimeField(verbose_name="远程在线", null=True, blank=True)

    class Meta:
        verbose_name = "电脑"
        verbose_name_plural = "电脑"

    def __str__(self):
        return self.hostname

    def presence(self, now=None):
        if self.last_seen is None:
            return "unknown"
        minutes = self.report_interval or 30
        minutes = min(1440, max(5, minutes))
        window = timedelta(minutes=minutes * 2) + timedelta(minutes=10)
        now = now or timezone.now()
        if self.last_seen >= now - window:
            return "online"
        return "offline"

    def remote_ready(self, now=None):
        if not self.device_key or self.remote_seen is None:
            return False
        now = now or timezone.now()
        return self.remote_seen >= now - timedelta(seconds=20)


class employee(models.Model):
    username = models.CharField(verbose_name="用户姓名", max_length=32, db_index=True)
    onboarddate = models.DateField(verbose_name="入职日期")
    offboarddate = models.DateField(verbose_name="离职日期", null=True, blank=True)
    companyoffice = models.ManyToManyField(
        verbose_name="办公室",
        to="company",
        related_name="useroffice",
        blank=True,
    )
    companydepartment = models.ManyToManyField(
        verbose_name="部门",
        to="company",
        related_name="userdepartment",
        blank=True,
    )

    class Meta:
        verbose_name = "员工"
        verbose_name_plural = "员工"

    def __str__(self):
        return self.username


class company(models.Model):
    firm = models.ForeignKey(
        verbose_name="所属公司",
        to="firm",
        on_delete=models.PROTECT,
        null=True,
        blank=True,
        related_name="orgs",
    )
    companyname = models.CharField(verbose_name="公司名称", max_length=64)
    companyoffice = models.CharField(verbose_name="办公室", max_length=32)
    companydepartment = models.CharField(verbose_name="部门", max_length=32)

    class Meta:
        verbose_name = "组织"
        verbose_name_plural = "组织"

    def __str__(self):
        return f"{self.companyname} / {self.companyoffice} / {self.companydepartment}"


class NetworkTestProfile(models.Model):
    firm = models.OneToOneField(
        verbose_name="所属公司",
        to="firm",
        on_delete=models.PROTECT,
        related_name="nettest_profile",
        null=True,
        blank=True,
    )
    ping_host = models.CharField(verbose_name="Ping 服务器", max_length=253)
    tracert_host = models.CharField(verbose_name="Tracert 服务器", max_length=253)
    shares = models.JSONField(verbose_name="共享文件", default=list, blank=True)

    class Meta:
        verbose_name = "网络测试配置"
        verbose_name_plural = "网络测试配置"

    def __str__(self):
        return f"{self.firm or '未归属公司'} 的网络测试"


class NetworkTestPass(models.Model):
    firm = models.ForeignKey(
        verbose_name="所属公司",
        to="firm",
        on_delete=models.PROTECT,
        related_name="nettest_passes",
        null=True,
        blank=True,
    )
    token = models.CharField(verbose_name="测试口令", max_length=80, unique=True, db_index=True)
    server_base = models.CharField(verbose_name="后台地址", max_length=200)
    created_by = models.ForeignKey(
        verbose_name="生成人",
        to="auth.User",
        on_delete=models.SET_NULL,
        null=True,
        blank=True,
        related_name="nettest_passes",
    )
    created_at = models.DateTimeField(verbose_name="生成时间", auto_now_add=True)
    expires_at = models.DateTimeField(verbose_name="过期时间", db_index=True)

    class Meta:
        verbose_name = "网络测试口令"
        verbose_name_plural = "网络测试口令"

    def __str__(self):
        return f"{self.firm or '未归属公司'} 的测试口令"

    @property
    def active(self):
        return self.expires_at > timezone.now()


class NetworkTestRun(models.Model):
    firm = models.ForeignKey(
        verbose_name="所属公司",
        to="firm",
        on_delete=models.PROTECT,
        related_name="nettest_runs",
        null=True,
        blank=True,
    )
    token_pass = models.ForeignKey(
        verbose_name="测试口令",
        to="NetworkTestPass",
        on_delete=models.SET_NULL,
        null=True,
        blank=True,
        related_name="runs",
    )
    hostname = models.CharField(verbose_name="计算机名", max_length=64)
    windows_user = models.CharField(verbose_name="当前用户", max_length=128)
    tested_at = models.DateTimeField(verbose_name="测试时间")
    received_at = models.DateTimeField(verbose_name="上传时间", auto_now_add=True, db_index=True)

    class Meta:
        verbose_name = "网络测试"
        verbose_name_plural = "网络测试"
        ordering = ["-received_at", "-id"]

    def __str__(self):
        return f"{self.hostname} {self.tested_at:%Y-%m-%d %H:%M}"


class NetworkTestRecord(models.Model):
    KIND_CHOICES = [
        ("ping", "连通"),
        ("tracert", "路由"),
        ("adapter", "网卡"),
        ("smb", "共享拷贝"),
    ]
    run = models.ForeignKey(
        verbose_name="测试",
        to="NetworkTestRun",
        on_delete=models.CASCADE,
        related_name="records",
    )
    kind = models.CharField(verbose_name="类型", max_length=16, choices=KIND_CHOICES)
    title = models.CharField(verbose_name="项目", max_length=160)
    ok = models.BooleanField(verbose_name="是否成功", null=True)
    summary = models.CharField(verbose_name="结果", max_length=500, blank=True, default="")
    detail = models.JSONField(verbose_name="详情", default=dict, blank=True)

    class Meta:
        verbose_name = "网络测试记录"
        verbose_name_plural = "网络测试记录"
        ordering = ["id"]

    def __str__(self):
        return self.title


class userTocomputer(models.Model):
    hostname = models.ManyToManyField(verbose_name="计算机名称", to="computers")
    username = models.ManyToManyField(verbose_name="用户", to="employee")
    assigndate = models.DateField(verbose_name="电脑分配时间")
    unassighdate = models.DateField(verbose_name="电脑交回时间", null=True, blank=True)

    class Meta:
        verbose_name = "分配记录"
        verbose_name_plural = "分配记录"

    def __str__(self):
        return f"分配记录 #{self.pk}"


class RemoteSession(models.Model):
    STATES = [
        ("pending", "等待确认"),
        ("accepted", "已允许"),
        ("rejected", "已拒绝"),
        ("active", "进行中"),
        ("ended", "已结束"),
        ("expired", "已过期"),
    ]
    computer = models.ForeignKey(
        verbose_name="电脑",
        to="computers",
        on_delete=models.CASCADE,
        related_name="remote_sessions",
    )
    requester = models.ForeignKey(
        verbose_name="发起人",
        to="auth.User",
        on_delete=models.CASCADE,
        related_name="remote_sessions",
    )
    requester_name = models.CharField(verbose_name="发起人姓名", max_length=150)
    state = models.CharField(verbose_name="状态", max_length=16, choices=STATES, default="pending", db_index=True)
    created_at = models.DateTimeField(verbose_name="发起时间", auto_now_add=True)
    expires_at = models.DateTimeField(verbose_name="确认截止")
    ended_at = models.DateTimeField(verbose_name="结束时间", null=True, blank=True)

    class Meta:
        verbose_name = "远程控制"
        verbose_name_plural = "远程控制"
        ordering = ["-id"]

    def __str__(self):
        return f"{self.computer} {self.state}"

    def expire_if_needed(self, now=None):
        if self.state != "pending":
            return False
        now = now or timezone.now()
        if self.expires_at > now:
            return False
        self.state = "expired"
        self.ended_at = now
        self.save(update_fields=["state", "ended_at"])
        return True


class RemoteTransfer(models.Model):
    KINDS = [("push", "传到电脑"), ("pull", "从电脑取回"), ("list", "列出文件")]
    STATES = [("pending", "等待"), ("ready", "可下载"), ("done", "完成"), ("failed", "失败")]
    session = models.ForeignKey(
        RemoteSession,
        verbose_name="远程控制",
        on_delete=models.CASCADE,
        related_name="transfers",
    )
    kind = models.CharField(verbose_name="方向", max_length=8, choices=KINDS)
    folder = models.CharField(verbose_name="文件夹", max_length=16)
    name = models.CharField(verbose_name="文件名", max_length=180, blank=True, default="")
    size = models.PositiveIntegerField(verbose_name="大小", default=0)
    state = models.CharField(verbose_name="状态", max_length=8, choices=STATES, default="pending")
    message = models.CharField(verbose_name="说明", max_length=200, blank=True, default="")
    payload = models.TextField(verbose_name="目录", blank=True, default="")
    stored = models.CharField(verbose_name="暂存名", max_length=64, blank=True, default="")
    created_at = models.DateTimeField(verbose_name="创建时间", auto_now_add=True)

    class Meta:
        verbose_name = "远程文件"
        verbose_name_plural = "远程文件"
        ordering = ["-id"]


class AccountAccess(models.Model):
    user = models.OneToOneField(
        settings.AUTH_USER_MODEL,
        verbose_name="账号",
        on_delete=models.CASCADE,
        related_name="access",
    )
    firms = models.ManyToManyField(
        "firm",
        verbose_name="可访问的公司",
        blank=True,
        related_name="account_access",
    )

    class Meta:
        verbose_name = "账号范围"
        verbose_name_plural = "账号范围"

    def __str__(self):
        return self.user.get_username()
