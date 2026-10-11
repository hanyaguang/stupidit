import django.db.models.deletion
from django.db import migrations, models


class Migration(migrations.Migration):

    dependencies = [
        ("api", "0011_account_access"),
    ]

    operations = [
        migrations.CreateModel(
            name="RemoteTransfer",
            fields=[
                ("id", models.BigAutoField(auto_created=True, primary_key=True, serialize=False, verbose_name="ID")),
                ("kind", models.CharField(choices=[("push", "传到电脑"), ("pull", "从电脑取回"), ("list", "列出文件")], max_length=8, verbose_name="方向")),
                ("folder", models.CharField(max_length=16, verbose_name="文件夹")),
                ("name", models.CharField(blank=True, default="", max_length=180, verbose_name="文件名")),
                ("size", models.PositiveIntegerField(default=0, verbose_name="大小")),
                ("state", models.CharField(choices=[("pending", "等待"), ("ready", "可下载"), ("done", "完成"), ("failed", "失败")], default="pending", max_length=8, verbose_name="状态")),
                ("message", models.CharField(blank=True, default="", max_length=200, verbose_name="说明")),
                ("payload", models.TextField(blank=True, default="", verbose_name="目录")),
                ("stored", models.CharField(blank=True, default="", max_length=64, verbose_name="暂存名")),
                ("created_at", models.DateTimeField(auto_now_add=True, verbose_name="创建时间")),
                (
                    "session",
                    models.ForeignKey(
                        on_delete=django.db.models.deletion.CASCADE,
                        related_name="transfers",
                        to="api.remotesession",
                        verbose_name="远程控制",
                    ),
                ),
            ],
            options={
                "verbose_name": "远程文件",
                "verbose_name_plural": "远程文件",
                "ordering": ["-id"],
            },
        ),
    ]
