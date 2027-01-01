import tempfile
import unittest
from unittest.mock import patch, Mock
from pathlib import Path
import portable as p


class PortableTests(unittest.TestCase):
    def test_login_never_stops_running_profile(self):
        app = Mock(running=True, paused=False, closing=False, busy=False)
        p.Launcher.login_start(app)
        app.switch.assert_not_called()
        app.running = False
        p.Launcher.login_start(app)
        app.switch.assert_called_once_with(True)

    def test_sessions(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            path = p.session_path(folder)
            p.Journal(path, True).write("START")
            self.assertEqual(p.session_path(folder, path.name), path)
            self.assertNotEqual(p.session_path(folder), path)
            self.assertEqual(p.session_path(folder, "../other.txt").parent, folder)

    def test_network_confirmation(self):
        self.assertFalse(p.confirmed_offline(2, False))
        self.assertTrue(p.confirmed_offline(3, False))
        self.assertFalse(p.confirmed_offline(1, True))
        self.assertTrue(p.confirmed_offline(2, True))
        with patch.object(p,"youtube_result",return_value="DNS"), patch.object(p,"internet_result",side_effect=["TLS","OK"]):
            yt, online, msg = p.connection_state(None)
            self.assertFalse(yt)
            self.assertTrue(online)
            self.assertIn("YouTube=DNS",msg)
        with patch.object(p.subprocess,"check_output",return_value=b"User-agent: YouTube\n200"):
            self.assertEqual(p.youtube_result(None),"OK")

    def test_journal(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/"logs"/"RazZapret.txt"
            j = p.Journal(path)
            j.write("off")
            self.assertFalse(path.exists())
            j.enabled = True
            j.write("first", ValueError("private"))
            j = p.Journal(path, True)
            j.write("second")
            content = path.read_text(encoding="utf-8")
            self.assertIn("first / ValueError", content)
            self.assertNotIn("private", content)
            self.assertIn("second", content)
            j.enabled = False
            j.write("stop")
            self.assertEqual(content, path.read_text(encoding="utf-8"))
            j.delete()
            self.assertFalse(path.exists())

    def test_domains(self):
        self.assertEqual(p.domains("github.com https://github.com/x"), ["github.com"])
        self.assertRaises(ValueError, p.domains, "bad")

    def test_login(self):
        with tempfile.TemporaryDirectory() as tmp, patch.object(p, "AGENT", Path(tmp)/"test.plist"):
            p.login(True)
            self.assertEqual(p.plistlib.loads(p.AGENT.read_bytes())["ProgramArguments"][-1],"--login")
            p.login(False)
            self.assertFalse(p.AGENT.exists())

    def test_linux_unit(self):
        with patch.object(p, "MAC", False), patch.object(p, "output", return_value="loaded"), patch.object(Path,"exists",return_value=True):
            self.assertEqual(p.unit(),"zapret2.service")
        with patch.object(p, "MAC", False), patch.object(p,"unit",return_value="zapret.service"), patch.object(p,"active",return_value=True), patch.object(p.subprocess,"run") as run:
            p.change_service("zapret.service",True)
            self.assertEqual(run.call_args.args[0],["/usr/bin/systemctl","start","zapret.service"])

    def test_mac_vpn(self):
        with patch.object(p, "MAC", True), patch.object(p, "output", return_value="interface: utun50"):
            self.assertFalse(p.vpn())
        with patch.object(p, "MAC", True), patch.object(p, "output", return_value="interface: utun2"):
            self.assertTrue(p.vpn())

    def test_pause_resume(self):
        obj=Mock(process=None,busy=False,testing=False,running=True,owned=True,paused=False)
        obj.events.empty.return_value=True
        obj.mode.get.return_value=p.PROXY
        obj.pause.get.return_value=True
        with patch.object(p,"vpn",return_value=True):
            p.Launcher.monitor(obj)
            obj.switch.assert_called_once_with(False,pausing=True)
        obj.running=False
        obj.paused=True
        with patch.object(p,"vpn",return_value=False):
            p.Launcher.monitor(obj)
            obj.switch.assert_called_with(True)
        obj.switch.reset_mock()
        p.Launcher.monitor(obj)
        obj.switch.assert_not_called()


if __name__=="__main__":
    unittest.main()
