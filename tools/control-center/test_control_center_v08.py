"""Synthetic tests: no Windows service is contacted."""
import importlib.util
import pathlib
import subprocess
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("cc", pathlib.Path(__file__).with_name("control_center_v08.py"))
cc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cc)

class NativeControlTests(unittest.TestCase):
    def setUp(self):
        cc.stop.clear()
        cc.service_refresh.clear()
        cc.group_state.update(running=True, message="", steps=[])
        self.addCleanup(cc.service_refresh.clear)

    def invoke(self, action, names):
        self.assertTrue(cc.action_lock.acquire(blocking=False))
        cc.run_group(action, names)
        self.assertFalse(cc.group_state["running"])
        self.assertFalse(cc.action_lock.locked())
        self.assertTrue(cc.service_refresh.is_set())

    def test_native_scope_and_return_codes(self):
        for verb, code, expected in [("start", 0, True), ("start", 1056, True),
                                     ("stop", 1062, True), ("start", 5, False)]:
            result = subprocess.CompletedProcess([], code, "native output", "")
            with patch.object(cc.subprocess, "run", return_value=result) as run:
                self.assertEqual(cc.native_request(verb, "_Zone0")[0], expected)
                self.assertEqual(run.call_args.args[0], [cc.SC, verb, "_Zone0"])
        with self.assertRaises(ValueError):
            cc.native_request("start", "MSSQLSERVER")

    def test_start_continues_without_prechecks_or_wait(self):
        names = cc.NAMES
        outcomes = [(True, "accepted")] * len(names)
        outcomes[2] = (False, "access denied")
        with patch.object(cc, "native_request", side_effect=outcomes) as request, \
             patch.object(cc, "collect", side_effect=AssertionError("unexpected collect")), \
             patch.object(cc.stop, "wait", side_effect=AssertionError("unexpected wait")):
            self.invoke("start", names)
        self.assertEqual([x.args for x in request.call_args_list], [("start", n) for n in names])
        self.assertIn("1 erreur(s)", cc.group_state["message"])

    def test_stop_continues_after_exception(self):
        with patch.object(cc, "native_request", side_effect=[RuntimeError("test"), (True,"accepted")]) as request, \
             patch.object(cc.stop, "wait", side_effect=AssertionError("unexpected wait")):
            self.invoke("stop", ["_Account", "_Zone0"])
        self.assertEqual([x.args for x in request.call_args_list], [("stop","_Zone0"),("stop","_Account")])
        self.assertIn("1 erreur(s)", cc.group_state["message"])

    def test_restart_ready_services_not_blocked_by_pending_stop(self):
        with patch.object(cc, "native_request", return_value=(True,"accepted")) as request, \
             patch.object(cc, "collect", side_effect=[{"_Account":3,"_Zone0":1},{"_Account":1}]), \
             patch.object(cc.stop, "wait", return_value=False):
            self.invoke("restart", ["_Account","_Zone0"])
        self.assertEqual([x.args for x in request.call_args_list], [
            ("stop","_Zone0"),("stop","_Account"),("start","_Zone0"),("start","_Account")])

    def test_restart_failed_stop_not_relaunched(self):
        with patch.object(cc, "native_request", side_effect=[(False,"denied"),(True,"accepted"),(True,"accepted")]) as request, \
             patch.object(cc,"collect",return_value={"_Account":1}):
            self.invoke("restart", ["_Account","_Zone0"])
        self.assertEqual([x.args for x in request.call_args_list], [
            ("stop","_Zone0"),("stop","_Account"),("start","_Account")])

    def test_restart_timeout_never_starts_pending_service(self):
        with patch.object(cc,"native_request",return_value=(True,"accepted")) as request, \
             patch.object(cc,"collect",return_value={"_Zone0":3}), \
             patch.object(cc.time,"monotonic",side_effect=[0,31]):
            self.invoke("restart", ["_Zone0"])
        self.assertEqual([x.args for x in request.call_args_list],[("stop","_Zone0")])
        self.assertIn("1 erreur(s)",cc.group_state["message"])

if __name__ == "__main__":
    unittest.main()
