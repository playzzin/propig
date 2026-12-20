import runpy
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock

command = runpy.run_path(str(Path(__file__).resolve().parents[1] / "dashboard" / "TvCast.py"))["command"]


class TvTest(unittest.TestCase):
    def setUp(self):
        self.status = {"playerState": "PLAYING", "media": {"contentId": "AbcDE_f-012", "metadata": {"title": "바다"}}}
        self.tv = SimpleNamespace(app_display_name="YouTube",
            socket_client=SimpleNamespace(app_namespaces=["urn:x-cast:com.google.cast.media"]),
            media_controller=SimpleNamespace(update_status=lambda callback_function: callback_function(True, {"status":[self.status]})))
        self.play = Mock()
        self.pair = Mock(return_value=True)
        self.read = Mock()

    def call(self, text):
        return command(self.tv, text, self.pair, self.read, self.play)

    def test_read_does_not_play(self):
        self.assertEqual(self.call("status")["title"], "바다")
        self.tv.app_display_name = "other"
        self.assertEqual(self.call("status"), {})
        self.play.assert_not_called()

    def test_confirmation_requires_fresh_id_and_playing_state(self):
        def matches():
            return command(self.tv, "status", self.pair, self.read, self.play, "AbcDE_f-012").get("matched")
        self.assertTrue(matches())
        self.status["playerState"] = "BUFFERING"
        self.assertFalse(matches())
        self.status["playerState"] = "PLAYING"
        self.status["media"]["contentId"] = "different"
        self.assertFalse(matches())
        self.play.assert_not_called()

    def test_invalid_and_unpaired(self):
        for value in ("power", "youtube.com", "AbcDE_f-01\n", "1234567890;", "file:///tmp"):
            with self.assertRaises(ValueError):
                self.call(value)
        self.pair.return_value = False
        with self.assertRaises(RuntimeError):
            self.call("AbcDE_f-012")
        self.play.assert_not_called()

    def test_send_once(self):
        self.assertTrue(self.call("AbcDE_f-012")["sent"])
        self.play.assert_called_once_with(self.tv, "AbcDE_f-012")

    def test_no_retry_on_lost_response(self):
        self.play.side_effect = TimeoutError
        with self.assertRaises(TimeoutError):
            self.call("AbcDE_f-012")
        self.play.assert_called_once()


if __name__ == "__main__":
    unittest.main()
