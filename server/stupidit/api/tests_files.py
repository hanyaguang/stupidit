import shutil
import tempfile
from pathlib import Path

from django.contrib.auth.models import User
from django.core.files.uploadedfile import SimpleUploadedFile
from django.test import override_settings
from django.utils import timezone
from rest_framework.authtoken.models import Token
from rest_framework.test import APITestCase

from api import models


class RemoteFileTests(APITestCase):
    def setUp(self):
        self.folder = Path(tempfile.mkdtemp())
        self.override = override_settings(REMOTE_FILE_DIR=self.folder)
        self.override.enable()
        self.user = User.objects.create_user("file-admin", password="test-pass-123")
        self.other = User.objects.create_user("file-other", password="test-pass-123")
        self.token = Token.objects.create(user=self.user)
        self.other_token = Token.objects.create(user=self.other)
        firm = models.firm.objects.create(name="文件公司", code="fileco")
        self.computer = models.computers.objects.create(
            hostname="file-pc",
            ip="10.0.0.9",
            computerusernames="han",
            cpu="cpu",
            ram="8 GB",
            graphiccard="gpu",
            motherboard="board",
            model="model",
            sn="SN-FILE-1",
            firm=firm,
            device_key="file-device",
            remote_seen=timezone.now(),
        )
        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.token.key}")
        created = self.client.post("/api/remote/sessions/", {"computer": self.computer.id}, format="json")
        self.session_id = created.json()["id"]
        self.client.post(
            f"/api/remote/offers/{self.session_id}/accept/",
            {},
            format="json",
            HTTP_X_DEVICE_KEY="file-device",
        )

    def tearDown(self):
        self.override.disable()
        shutil.rmtree(self.folder, ignore_errors=True)

    def test_push_reaches_the_agent_and_rejects_other_paths(self):
        denied = self.client.post(
            f"/api/remote/sessions/{self.session_id}/transfers/",
            {"folder": "desktop", "file": SimpleUploadedFile("bad:name.txt", b"no")},
            format="multipart",
        )
        self.assertEqual(denied.status_code, 400)

        created = self.client.post(
            f"/api/remote/sessions/{self.session_id}/transfers/",
            {"folder": "desktop", "file": SimpleUploadedFile("note.txt", b"hello")},
            format="multipart",
        )
        self.assertEqual(created.status_code, 201, created.content)
        transfer_id = created.json()["id"]
        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.other_token.key}")
        hidden = self.client.get(f"/api/remote/sessions/{self.session_id}/transfers/{transfer_id}/")
        self.assertEqual(hidden.status_code, 404)
        self.client.credentials(HTTP_AUTHORIZATION=f"Token {self.token.key}")

        wrong = self.client.get(f"/api/remote/agent/transfers/{transfer_id}/", HTTP_X_DEVICE_KEY="other")
        self.assertEqual(wrong.status_code, 403)
        meta = self.client.get(f"/api/remote/agent/transfers/{transfer_id}/", HTTP_X_DEVICE_KEY="file-device")
        self.assertEqual(meta.json()["name"], "note.txt")
        body = self.client.get(f"/api/remote/agent/transfers/{transfer_id}/content/", HTTP_X_DEVICE_KEY="file-device")
        self.assertEqual(body.content, b"hello")
        done = self.client.post(
            f"/api/remote/agent/transfers/{transfer_id}/result/",
            {"ok": True},
            format="json",
            HTTP_X_DEVICE_KEY="file-device",
        )
        self.assertEqual(done.json()["state"], "done")
        self.assertEqual(done.json()["message"], "已保存到桌面")
        self.assertEqual(list(self.folder.iterdir()), [])

    def test_pull_and_list_only_work_for_the_open_session(self):
        listed = self.client.post(
            f"/api/remote/sessions/{self.session_id}/transfers/",
            {"kind": "list", "folder": "downloads"},
            format="json",
        )
        list_id = listed.json()["id"]
        self.client.post(
            f"/api/remote/agent/transfers/{list_id}/result/",
            {"files": [{"name": "a.txt", "size": 3}, {"name": "../b.txt", "size": 1}]},
            format="json",
            HTTP_X_DEVICE_KEY="file-device",
        )
        detail = self.client.get(f"/api/remote/sessions/{self.session_id}/transfers/{list_id}/")
        self.assertEqual(detail.json()["files"], [{"name": "a.txt", "size": 3}])

        pulled = self.client.post(
            f"/api/remote/sessions/{self.session_id}/transfers/",
            {"kind": "pull", "folder": "documents", "name": "a.txt"},
            format="json",
        )
        pull_id = pulled.json()["id"]
        self.client.post(
            f"/api/remote/agent/transfers/{pull_id}/result/",
            {"file": SimpleUploadedFile("a.txt", b"abc")},
            format="multipart",
            HTTP_X_DEVICE_KEY="file-device",
        )
        download = self.client.get(f"/api/remote/sessions/{self.session_id}/transfers/{pull_id}/download/")
        self.assertEqual(download.content, b"abc")
        self.assertIn("a.txt", download["Content-Disposition"])
        missing = self.client.get(f"/api/remote/sessions/{self.session_id}/transfers/{pull_id}/download/")
        self.assertEqual(missing.status_code, 404)

        self.client.post(f"/api/remote/sessions/{self.session_id}/end/")
        closed = self.client.post(
            f"/api/remote/sessions/{self.session_id}/transfers/",
            {"kind": "list", "folder": "desktop"},
            format="json",
        )
        self.assertEqual(closed.status_code, 409)
