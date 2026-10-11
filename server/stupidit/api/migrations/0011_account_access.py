from django.conf import settings
from django.db import migrations, models


class Migration(migrations.Migration):

    dependencies = [
        migrations.swappable_dependency(settings.AUTH_USER_MODEL),
        ("api", "0010_remote_session"),
    ]

    operations = [
        migrations.CreateModel(
            name="AccountAccess",
            fields=[
                ("id", models.BigAutoField(auto_created=True, primary_key=True, serialize=False, verbose_name="ID")),
                (
                    "user",
                    models.OneToOneField(
                        on_delete=models.CASCADE,
                        related_name="access",
                        to=settings.AUTH_USER_MODEL,
                        verbose_name="账号",
                    ),
                ),
                (
                    "firms",
                    models.ManyToManyField(
                        blank=True,
                        related_name="account_access",
                        to="api.firm",
                        verbose_name="可访问的公司",
                    ),
                ),
            ],
            options={
                "verbose_name": "账号范围",
                "verbose_name_plural": "账号范围",
            },
        ),
    ]
