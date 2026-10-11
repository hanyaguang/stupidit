from django.contrib.auth.models import User
from django.utils import timezone
from rest_framework.authtoken.models import Token
from rest_framework.test import APITestCase

from api import models


PASSWORD = "Scope-pass-9x"


def computer(hostname, firm):
    return models.computers.objects.create(
        hostname=hostname,
        ip="10.0.0.9",
        computerusernames="user",
        cpu="cpu",
        ram="8 GB",
        graphiccard="gpu",
        motherboard="board",
        model="model",
        sn=hostname,
        firm=firm,
        device_key=f"key-{hostname}",
        remote_seen=timezone.now(),
    )


class AccountAccessTests(APITestCase):
    def setUp(self):
        self.manager = User.objects.create_user("account-manager", password="test-pass-123", is_staff=True)
        self.manager_token = Token.objects.create(user=self.manager)
        self.legacy = User.objects.create_user("account-legacy", password="test-pass-123")
        self.legacy_token = Token.objects.create(user=self.legacy)
        self.firm_a = models.firm.objects.create(name="甲公司", code="scope-a")
        self.firm_b = models.firm.objects.create(name="乙公司", code="scope-b")
        self.computer_a = computer("scope-a-pc", self.firm_a)
        self.computer_b = computer("scope-b-pc", self.firm_b)
        self.loose = computer("scope-loose", None)
        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.manager_token.key}")

    def test_manager_limits_a_user_to_one_firm(self):
        created = self.client.post(
            "/api/accounts/",
            {"username": "scope-user", "password": PASSWORD, "confirm": PASSWORD, "firms": [self.firm_a.id]},
            format="json",
        )
        self.assertEqual(created.status_code, 201, created.content)
        body = created.json()
        self.assertFalse(body["sees_all"])
        self.assertEqual(body["firms"][0]["code"], "scope-a")
        user = User.objects.get(username="scope-user")
        token = Token.objects.create(user=user)

        self.client.credentials(HTTP_AUTHORIZATION=f"Token {token.key}")
        listed = self.client.get("/api/computers/")
        self.assertEqual(listed.status_code, 200)
        hostnames = {item["hostname"] for item in listed.json()}
        self.assertEqual(hostnames, {"scope-a-pc"})
        firms = self.client.get("/api/firms/")
        self.assertEqual([item["code"] for item in firms.json()], ["scope-a"])
        denied = self.client.post("/api/remote/sessions/", {"computer": self.computer_b.id}, format="json")
        self.assertEqual(denied.status_code, 400)
        self.assertEqual(denied.json()["computer"], "电脑不存在")
        allowed = self.client.post("/api/remote/sessions/", {"computer": self.computer_a.id}, format="json")
        self.assertEqual(allowed.status_code, 201)
        self.assertEqual(self.client.get("/api/accounts/").status_code, 403)
        self.assertEqual(self.client.post("/api/firms/", {"name": "新公司", "code": "scope-new"}, format="json").status_code, 403)
        self.assertEqual(self.client.get(f"/api/nettest/profiles/{self.firm_b.id}/").status_code, 403)
        self.assertEqual(self.client.get("/api/nettest/profiles/0/").status_code, 403)

        me = self.client.get("/api/auth/me/")
        self.assertFalse(me.json()["staff"])

    def test_users_without_a_scope_and_staff_still_see_every_computer(self):
        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.legacy_token.key}")
        listed = self.client.get("/api/computers/")
        hostnames = {item["hostname"] for item in listed.json()}
        self.assertEqual(hostnames, {"scope-a-pc", "scope-b-pc", "scope-loose"})
        self.assertEqual(self.client.get("/api/accounts/").status_code, 403)

        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.manager_token.key}")
        me = self.client.get("/api/auth/me/")
        self.assertTrue(me.json()["staff"])
        rows = self.client.get("/api/accounts/").json()
        legacy = next(item for item in rows if item["username"] == "account-legacy")
        self.assertTrue(legacy["sees_all"])
        self.assertEqual(legacy["firms"], [])

    def test_password_reset_and_delete_rules(self):
        created = self.client.post(
            "/api/accounts/",
            {"username": "scope-reset", "password": PASSWORD, "confirm": PASSWORD, "firms": [self.firm_a.id]},
            format="json",
        )
        account_id = created.json()["id"]
        changed = self.client.patch(
            f"/api/accounts/{account_id}/",
            {"password": "Scope-pass-8y", "confirm": "Scope-pass-8y", "firms": [self.firm_b.id]},
            format="json",
        )
        self.assertEqual(changed.status_code, 200, changed.content)
        self.assertEqual(changed.json()["firms"][0]["code"], "scope-b")

        self.client.credentials()
        login = self.client.post(
            "/api/auth/login/",
            {"username": "scope-reset", "password": "Scope-pass-8y"},
            format="json",
        )
        self.assertEqual(login.status_code, 200, login.content)

        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.manager_token.key}")
        self.assertEqual(self.client.delete(f"/api/accounts/{self.manager.id}/").status_code, 400)
        removed = self.client.delete(f"/api/accounts/{account_id}/")
        self.assertEqual(removed.status_code, 204)
        self.assertFalse(User.objects.filter(username="scope-reset").exists())
        self.assertEqual(self.client.delete(f"/api/accounts/{account_id}/").status_code, 404)
        empty = self.client.post(
            "/api/accounts/",
            {"username": "scope-empty", "password": PASSWORD, "confirm": PASSWORD, "firms": []},
            format="json",
        )
        self.assertEqual(empty.status_code, 400)
