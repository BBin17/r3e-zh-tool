import hashlib
import io
import json
import os
import subprocess
import sys
import tempfile
import unittest
from urllib.error import URLError
from pathlib import Path
from unittest import mock

from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey

import translation_pack
import updater


class UpdateFilesTest(unittest.TestCase):

    def test_native_python_compatibility_marker_counts_published_stable_releases(self):
        from release_signing import needs_legacy_csv

        def release(tag, **fields):
            return {"tag_name": tag, "published_at": "2026-12-11", "prerelease": False, "draft": False, **fields}

        published = [release(f"v0.4.{i}") for i in (0, 1, 2, 4, 5, 6, 8)]
        noise = [release("v0.3.44"), release("v0.4.0"), release("v0.4.3", draft=True),
                 release("v0.4.7", prerelease=True), release("v0.4.9", published_at=None)]
        self.assertTrue(needs_legacy_csv("v0.4.10", published + noise))
        self.assertFalse(needs_legacy_csv("v0.4.11", published + [release("v0.4.10")] + noise))
        self.assertTrue(needs_legacy_csv("v0.4.10", published + [release("v0.4.10")] + noise))

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="更新 %R3E_TEST% ")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.exe = self.root / updater.EXE_NAME
        self.new_exe = self.root / ".r3e-update-test.exe"
        self.exe.write_bytes(b"old exe")
        self.new_exe.write_bytes(b"new exe")
        self.checksum = hashlib.sha256(b"new exe").hexdigest()

    def test_replaces_program_in_unicode_percent_path(self):
        updater.replace_update_file(self.exe, self.new_exe, self.checksum)
        self.assertEqual(self.exe.read_bytes(), b"new exe")

    def test_failed_exe_replace_keeps_original_file(self):
        with mock.patch.object(os, "replace", side_effect=PermissionError("locked")):
            with self.assertRaises(PermissionError):
                updater.replace_update_file(self.exe, self.new_exe, self.checksum, timeout=0)
        self.assertEqual(self.exe.read_bytes(), b"old exe")
        self.assertEqual({self.exe, self.new_exe}, set(self.root.iterdir()))

    def test_changed_download_cannot_replace_exe(self):
        self.new_exe.write_bytes(b"changed exe")
        with self.assertRaisesRegex(updater.UpdateError, "已变更"):
            updater.replace_update_file(self.exe, self.new_exe, self.checksum)
        self.assertEqual(self.exe.read_bytes(), b"old exe")

    @unittest.skipUnless(os.name == "nt", "Windows update helper")
    def test_helper_creates_shortcut_after_replacement(self):
        import setup_tool

        process = subprocess.Popen([sys.executable, "-c", "pass"])
        process.wait(timeout=10)
        shortcut = self.root / "desktop.lnk"
        start_menu = self.root / "start.lnk"
        start_menu.touch()
        with mock.patch.object(setup_tool, "desktop_shortcut_path", return_value=shortcut), \
             mock.patch.object(setup_tool, "shortcut_paths", return_value=[start_menu, shortcut]), \
             mock.patch.object(setup_tool, "make_shortcut") as create, \
             mock.patch.object(updater.subprocess, "Popen") as launch:
            result = updater.run_update_helper([str(process.pid), str(self.exe),
                                                str(self.new_exe), self.checksum])
        self.assertEqual(result, 0)
        self.assertEqual(create.call_args_list, [mock.call(shortcut, self.exe), mock.call(start_menu, self.exe)])
        self.assertFalse(self.new_exe.exists())
        launch.assert_called_once()

    @unittest.skipUnless(os.name == "nt", "Windows update helper")
    def test_legacy_helper_preserves_installed_csv_and_installs_the_matching_exe(self):
        import setup_tool

        legacy_exe = self.new_exe.rename(self.root / updater.LEGACY_EXE_DOWNLOAD)
        marker = self.root / updater.LEGACY_CSV_DOWNLOAD
        marker.write_bytes(updater.LEGACY_CSV_CONTENT)
        old_csv = self.root / updater.LEGACY_CSV_NAME
        old_csv.write_bytes(b"previous local translation table")
        helper = self.root / "helper.exe"
        helper.write_bytes(legacy_exe.read_bytes())
        process = subprocess.Popen([sys.executable, "-c", "pass"])
        process.wait(timeout=10)
        with mock.patch.object(updater.sys, "executable", str(helper)), \
             mock.patch.object(setup_tool, "register_installed_app"), \
             mock.patch.object(setup_tool, "desktop_shortcut_path", return_value=self.root / "desktop.lnk"), \
             mock.patch.object(setup_tool, "shortcut_paths", return_value=[]), \
             mock.patch.object(setup_tool, "make_shortcut"), \
             mock.patch.object(updater.subprocess, "Popen") as launch:
            result = updater.run_update_helper([str(process.pid), str(self.exe),
                                                str(legacy_exe), str(marker)])
        self.assertEqual(result, 0)
        self.assertEqual(self.exe.read_bytes(), b"new exe")
        self.assertEqual(old_csv.read_bytes(), b"previous local translation table")
        self.assertFalse(marker.exists())
        self.assertFalse(legacy_exe.exists())
        launch.assert_called_once()


class DownloadUpdateTest(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.root = Path(workspace.name)
        self.info = {"tag": "v0.3.28", "assets": {name: name for name in (
            updater.EXE_NAME, updater.SUMS_NAME, updater.SUMS_SIGNATURE_NAME)}}
        self.exe_contents = b"new exe"
        digest = hashlib.sha256(self.exe_contents).hexdigest()
        self.manifest = (updater.manifest_header(self.info["tag"]) + f"{digest}  {updater.EXE_NAME}\n").encode()
        key = Ed25519PrivateKey.generate()
        self.signature = key.sign(translation_pack.MANIFEST_DOMAIN + self.manifest)
        pub = self.root / translation_pack.PUBLIC_KEY_NAME
        pub.write_bytes(key.public_key().public_bytes_raw())
        self.enterContext(mock.patch.object(translation_pack, "bundled_path", return_value=pub))
        self.enterContext(mock.patch.object(updater, "_read_small", side_effect=self.read_small))
        self.request_mock = self.enterContext(mock.patch.object(updater, "_request", side_effect=self.request))

    def read_small(self, name):
        return {updater.SUMS_NAME: self.manifest, updater.SUMS_SIGNATURE_NAME: self.signature}[name]

    def request(self, name, timeout):
        response = io.BytesIO(self.exe_contents)
        response.headers = {"Content-Length": str(len(self.exe_contents))}
        return response

    def test_download_after_manifest_verification(self):
        downloaded = updater.download_update(self.info, self.root)
        self.assertEqual(downloaded["exe"].read_bytes(), self.exe_contents)
        self.assertEqual(downloaded["sha256"], hashlib.sha256(self.exe_contents).hexdigest())

    def test_missing_signature_is_rejected_before_download(self):
        del self.info["assets"][updater.SUMS_SIGNATURE_NAME]
        with self.assertRaisesRegex(updater.UpdateError, "SHA256SUMS.sig"):
            updater.download_update(self.info, self.root)
        self.request_mock.assert_not_called()

    def test_modified_manifest_is_rejected_before_download(self):
        self.manifest += b"extra data"
        with self.assertRaisesRegex(updater.UpdateError, "签名验证失败"):
            updater.download_update(self.info, self.root)
        self.request_mock.assert_not_called()

    def test_old_signed_manifest_cannot_be_relabelled(self):
        self.info["tag"] = "v9.0.0"
        with self.assertRaisesRegex(updater.UpdateError, "版本不一致"):
            updater.download_update(self.info, self.root)
        self.request_mock.assert_not_called()

    def test_wrong_exe_checksum_removes_download(self):
        self.exe_contents += b"unexpected bytes"
        with self.assertRaisesRegex(updater.UpdateError, "校验失败"):
            updater.download_update(self.info, self.root)
        self.assertEqual(list(self.root.glob("*.exe")), [])


class UpdateMirrorTest(unittest.TestCase):
    def setUp(self):
        workspace = tempfile.TemporaryDirectory()
        self.addCleanup(workspace.cleanup)
        self.root = Path(workspace.name)
        self.tag = "v0.3.34"
        self.exe = b"signed release executable"
        self.manifest = (updater.manifest_header(self.tag)
                         + f"{hashlib.sha256(self.exe).hexdigest()}  {updater.EXE_NAME}\n").encode()
        key = Ed25519PrivateKey.generate()
        signature = key.sign(translation_pack.MANIFEST_DOMAIN + self.manifest)
        (self.root / translation_pack.PUBLIC_KEY_NAME).write_bytes(key.public_key().public_bytes_raw())
        self.mirror_repo = "test-account/test-mirror"
        (self.root / updater.MIRROR_CONFIG).write_text(self.mirror_repo, encoding="ascii")
        self.enterContext(mock.patch.object(updater, "bundled_path", side_effect=self.root.joinpath))
        self.enterContext(mock.patch.object(translation_pack, "bundled_path", side_effect=self.root.joinpath))
        self.github_api = updater.API_URL.format(repo=updater.GITHUB_REPO)
        self.mirror_api = updater.MIRROR_API.format(repo=self.mirror_repo)
        self.github_download = "https://github.com/test/"
        self.mirror_download = "https://gitee.com/test/"
        self.responses = {
            self.github_api: self.release(self.github_download, self.tag),
            f"{self.mirror_api}/latest": self.release(self.mirror_download, self.tag),
            f"{self.mirror_api}/tags/{self.tag}": self.release(self.mirror_download, self.tag),
        }
        for prefix in (self.github_download, self.mirror_download):
            self.responses.update({
                prefix + updater.SUMS_NAME: self.manifest,
                prefix + updater.SUMS_SIGNATURE_NAME: signature,
                prefix + updater.EXE_NAME: self.exe,
            })
        self.request_mock = self.enterContext(mock.patch.object(updater, "_request", side_effect=self.request))

    def release(self, prefix, tag):
        return json.dumps({
            "tag_name": tag,
            "html_url": prefix,
            "body": f"See {prefix} for details",
            "assets": [{"name": name, "browser_download_url": prefix + name}
                       for name in (updater.EXE_NAME, updater.SUMS_NAME, updater.SUMS_SIGNATURE_NAME)],
        }).encode()

    def request(self, url, timeout):
        payload = self.responses[url]
        if isinstance(payload, Exception):
            raise payload
        response = io.BytesIO(payload)
        response.headers = {"Content-Length": str(len(payload))}
        return response

    def test_successful_primary_check_only_queries_github(self):
        self.assertFalse(updater.check(self.tag)["newer"])
        self.request_mock.assert_called_once_with(self.github_api, 15)

    def test_primary_timeout_checks_and_downloads_from_mirror_with_github_link(self):
        self.responses[self.github_api] = TimeoutError()
        info = updater.check("0.3.33")
        self.assertTrue(info["newer"])
        self.assertEqual(info["url"], f"https://github.com/{updater.GITHUB_REPO}/releases/tag/{self.tag}")
        self.assertEqual(info["notes"], "")
        self.assertEqual(updater.download_update(info, self.root)["exe"].read_bytes(), self.exe)

    def test_mirror_metadata_requires_valid_signature_before_announcing_update(self):
        self.responses[self.github_api] = b"not JSON"
        self.responses[self.mirror_download + updater.SUMS_SIGNATURE_NAME] = b"bad signature"
        with self.assertRaisesRegex(updater.UpdateError, "版本信息无效"):
            updater.check("0.3.33")
        self.request_mock.assert_any_call(self.mirror_download + updater.SUMS_SIGNATURE_NAME, 15)

    def test_github_download_failure_retries_the_same_tag(self):
        self.responses[self.github_download + updater.EXE_NAME] = TimeoutError()
        info = updater.check("0.3.33")
        downloaded = updater.download_update(info, self.root)
        self.assertEqual(downloaded["exe"].read_bytes(), self.exe)
        self.request_mock.assert_any_call(f"{self.mirror_api}/tags/{self.tag}", 15)
        self.assertEqual(list(self.root.glob("*.exe")), [downloaded["exe"]])

    def test_mirror_cannot_substitute_a_different_tag(self):
        self.responses[self.github_download + updater.EXE_NAME] = TimeoutError()
        self.responses[f"{self.mirror_api}/tags/{self.tag}"] = self.release(self.mirror_download, "v0.3.33")
        with self.assertRaisesRegex(updater.UpdateError, "下载中断"):
            updater.download_update(updater.check("0.3.33"), self.root)
        urls = [call.args[0] for call in self.request_mock.call_args_list]
        self.assertNotIn(self.mirror_download + updater.EXE_NAME, urls)
        self.assertEqual(list(self.root.glob("*.exe")), [])

    def test_mirror_network_error_does_not_expose_address(self):
        self.responses[self.github_api] = TimeoutError()
        info = updater.check("0.3.33")
        self.responses[self.mirror_download + updater.EXE_NAME] = URLError(self.mirror_download)
        with self.assertRaises(updater.UpdateError) as error:
            updater.download_update(info, self.root)
        self.assertNotIn(self.mirror_download, str(error.exception))
        self.assertEqual(list(self.root.glob("*.exe")), [])

    def test_source_order_uses_mirror_only_when_meaningfully_faster(self):
        sources = [
            {"kind": "github", "info": {"assets": {updater.EXE_NAME: "github"}}},
            {"kind": "mirror", "info": {"assets": {updater.EXE_NAME: "mirror"}}},
        ]
        with mock.patch.object(updater, "_probe_source",
                               side_effect=lambda url: 12 if url == "mirror" else 10):
            self.assertEqual([item["kind"] for item in updater._source_order(sources)],
                             ["mirror", "github"])
        with mock.patch.object(updater, "_probe_source",
                               side_effect=lambda url: 10.5 if url == "mirror" else 10):
            self.assertEqual([item["kind"] for item in updater._source_order(sources)],
                             ["github", "mirror"])

    def test_source_order_uses_mirror_when_github_probe_fails(self):
        sources = [
            {"kind": "github", "info": {"assets": {updater.EXE_NAME: "github"}}},
            {"kind": "mirror", "info": {"assets": {updater.EXE_NAME: "mirror"}}},
        ]
        def probe(url):
            if url == "github":
                raise updater.UpdateError("offline")
            return 10
        with mock.patch.object(updater, "_probe_source", side_effect=probe):
            self.assertEqual([item["kind"] for item in updater._source_order(sources)],
                             ["mirror", "github"])


if __name__ == "__main__":
    unittest.main()
