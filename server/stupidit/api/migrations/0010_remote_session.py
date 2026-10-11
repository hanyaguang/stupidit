from django.conf import settings
from django.db import migrations, models
import django.db.models.deletion


class Migration(migrations.Migration):

    dependencies = [
        migrations.swappable_dependency(settings.AUTH_USER_MODEL),
        ("api", "0009_nettest_unassigned"),
    ]

    operations = [
        migrations.AddField(
            model_name="computers",
            name="device_key",
            field=models.CharField(blank=True, default="", max_length=64, verbose_name="远程设备密钥"),
        ),
        migrations.AddField(
            model_name="computers",
            name="remote_seen",
            field=models.DateTimeField(blank=True, null=True, verbose_name="远程在线"),
        ),
        migrations.CreateModel(
            name="RemoteSession",
            fields=[
                ("id", models.BigAutoField(auto_created=True, primary_key=True, serialize=False, verbose_name="ID")),
                ("requester_name", models.CharField(max_length=150, verbose_name="发起人姓名")),
                ("state", models.CharField(choices=[("pending", "等待确认"), ("accepted", "已允许"), ("rejected", "已拒绝"), ("active", "进行中"), ("ended", "已结束"), ("expired", "已过期")], db_index=True, default="pending", max_length=16, verbose_name="状态")),
                ("created_at", models.DateTimeField(auto_now_add=True, verbose_name="发起时间")),
                ("expires_at", models.DateTimeField(verbose_name="确认截止")),
                ("ended_at", models.DateTimeField(blank=True, null=True, verbose_name="结束时间")),
                ("computer", models.ForeignKey(on_delete=django.db.models.deletion.CASCADE, related_name="remote_sessions", to="api.computers", verbose_name="电脑")),
                ("requester", models.ForeignKey(on_delete=django.db.models.deletion.CASCADE, related_name="remote_sessions", to=settings.AUTH_USER_MODEL, verbose_name="发起人")),
            ],
            options={
                "verbose_name": "远程控制",
                "verbose_name_plural": "远程控制",
                "ordering": ["-id"],
            },
        ),
    ]
