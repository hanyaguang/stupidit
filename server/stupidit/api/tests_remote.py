from django.contrib.auth.models import User
from django.utils import timezone
from rest_framework.authtoken.models import Token
from rest_framework.test import APITestCase

from api import models


class RemoteSessionTests(APITestCase):
    def setUp(self):
        self.user = User.objects.create_user("remote-admin", password="test-pass-123")
        self.other = User.objects.create_user("remote-other", password="test-pass-123")
        self.token = Token.objects.create(user=self.user)
        self.other_token = Token.objects.create(user=self.other)
        self.firm = models.firm.objects.create(name="测试公司", code="rtest")
        self.computer = models.computers.objects.create(
            hostname="pc",
            ip="10.0.0.8",
            computerusernames="han",
            cpu="cpu",
            ram="8 GB",
            graphiccard="gpu",
            motherboard="board",
            model="model",
            sn="SN-REMOTE-1",
            firm=self.firm,
            device_key="device-key-1",
            remote_seen=timezone.now(),
        )
        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.token.key}")

    def test_session_requires_a_live_client_and_hides_the_device_key(self):
        listed = self.client.get("/api/computers/")
        self.assertEqual(listed.status_code, 200)
        self.assertNotIn("device_key", listed.json()[0])
        self.assertTrue(listed.json()[0]["remote_ready"])

        self.computer.remote_seen = None
        self.computer.save(update_fields=["remote_seen"])
        denied = self.client.post("/api/remote/sessions/", {"computer": self.computer.id}, format="json")
        self.assertEqual(denied.status_code, 409)

    def test_offer_accept_and_stream_auth(self):
        created = self.client.post("/api/remote/sessions/", {"computer": self.computer.id}, format="json")
        self.assertEqual(created.status_code, 201)
        session_id = created.json()["id"]
        busy = self.client.post("/api/remote/sessions/", {"computer": self.computer.id}, format="json")
        self.assertEqual(busy.status_code, 409)

        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.other_token.key}")
        hidden = self.client.get(f"/api/remote/sessions/{session_id}/")
        self.assertEqual(hidden.status_code, 404)
        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.token.key}")

        empty = self.client.get("/api/remote/offers/?sn=SN-REMOTE-1", HTTP_X_DEVICE_KEY="wrong")
        self.assertEqual(empty.json()["offers"], [])
        offers = self.client.get("/api/remote/offers/?sn=SN-REMOTE-1", HTTP_X_DEVICE_KEY="device-key-1")
        self.assertEqual(offers.json()["offers"][0]["id"], session_id)
        self.assertIn("/remote/agent/", offers.json()["offers"][0]["stream_url"])

        accepted = self.client.post(
            f"/api/remote/offers/{session_id}/accept/",
            {},
            format="json",
            HTTP_X_DEVICE_KEY="device-key-1",
        )
        self.assertEqual(accepted.status_code, 200)
        viewer = self.client.get(f"/api/remote/sessions/{session_id}/stream-auth/?role=viewer")
        self.assertEqual(viewer.status_code, 200)
        agent = self.client.get(
            f"/api/remote/sessions/{session_id}/stream-auth/?role=agent",
            HTTP_X_DEVICE_KEY="device-key-1",
        )
        self.assertEqual(agent.status_code, 200)
        self.assertEqual(models.RemoteSession.objects.get(pk=session_id).state, "active")
        stranger = self.client.get(
            f"/api/remote/sessions/{session_id}/stream-auth/?role=agent",
            HTTP_X_DEVICE_KEY="other-device",
        )
        self.assertEqual(stranger.status_code, 403)
