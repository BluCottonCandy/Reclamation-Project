"""Offline safety checks for the deployment handshake embedded in the workflow."""
import ast
from pathlib import Path
import textwrap
import unittest
from unittest.mock import Mock


class Clock:
    now = 0

    def monotonic(self):
        return self.now

    def sleep(self, seconds):
        self.now += seconds


def workflow_functions():
    text = (Path(__file__).parents[1] / '.github/workflows/networkbay-update.yml').read_text(encoding='utf-8-sig')
    script = text.rsplit("python3 - <<'PY'", 1)[1].split('\n          PY', 1)[0]
    tree = ast.parse(textwrap.dedent(script))
    tree.body = [node for node in tree.body if not isinstance(node, ast.If)]
    namespace = {'__name__': 'offline_test'}
    exec(compile(tree, '<workflow>', 'exec'), namespace)
    namespace['secrets'] = Mock(token_hex=Mock(return_value='a' * 32))
    namespace['time'] = Clock()
    return namespace


class RoundEndHandshakeTest(unittest.TestCase):
    def run_case(self, receipt_state=None, power_state='running', transition=None, limit=120, failures=()):
        ns = workflow_functions()
        receipt = {'ticket': 'old', 'state': receipt_state} if receipt_state else None
        calls = []
        stopped = False
        reads = iter(failures)
        def api(path, method='GET', payload=None):
            nonlocal receipt, stopped
            calls.append((path, method, payload))
            if path == '/command' and 'queue' in payload['command']:
                if receipt_state != 'unsupported':
                    receipt = {'ticket': 'a' * 32, 'state': receipt_state or 'pending'}
                return None
            if path.startswith('/files/contents'):
                code = next(reads, None)
                if code:
                    raise ns['PanelHttpError']('/files/read', code)
                return receipt.copy() if receipt else None
            if path == '/power':
                self.assertEqual(receipt, {'ticket': 'a' * 32, 'state': 'ready'})
                self.assertEqual(payload, {'signal': 'stop'})
                stopped = True
                return None
            raise AssertionError('Unexpected API operation: ' + path)
        def state():
            nonlocal receipt
            if stopped:
                return 'offline'
            if transition and ns['time'].now >= 10:
                receipt = {'ticket': 'a' * 32, 'state': transition}
                return power_state
            return 'running'
        return ns, calls, lambda: ns['wait_for_round_end'](api, state, limit)

    def test_direct_read_recovers_after_acknowledgement(self):
        ns, calls, run = self.run_case(transition='ready', failures=(404, None, 400, 503))
        run()
        self.assertEqual(sum(path == '/power' for path, _, _ in calls), 1)

    def test_persistent_read_failure_does_not_stop_server(self):
        ns, calls, run = self.run_case(failures=(None, 400, 400, 400, 400))
        with self.assertRaisesRegex(ns['StageError'], 'after four reads'):
            run()
        self.assertFalse(any(path == '/power' for path, _, _ in calls))

    def test_matching_round_boundary_and_offline_state_allow_deployment(self):
        ns, calls, run = self.run_case(power_state='offline', transition='ready')
        run()
        self.assertTrue(any('queue' in (payload or {}).get('command', '') for _, _, payload in calls))
        self.assertEqual(sum(path == '/power' for path, _, _ in calls), 1)

    def test_unexpected_shutdown_never_counts_as_a_round_boundary(self):
        ns, calls, run = self.run_case(power_state='offline', transition='pending')
        with self.assertRaises(ns['StageError']):
            run()
        self.assertFalse(any(path == '/power' for path, _, _ in calls))

    def test_panel_auto_restart_is_stopped_only_after_matching_round_boundary(self):
        ns, calls, run = self.run_case(power_state='starting', transition='ready')
        run()
        self.assertEqual(sum(path == '/power' for path, _, _ in calls), 1)

    def test_running_server_is_stopped_only_after_matching_round_boundary(self):
        ns, calls, run = self.run_case(power_state='running', transition='ready')
        run()
        self.assertEqual(sum(path == '/power' for path, _, _ in calls), 1)

    def test_missing_support_does_not_stop_the_server(self):
        ns, calls, run = self.run_case(receipt_state='unsupported')
        with self.assertRaisesRegex(ns['StageError'], 'did not acknowledge'):
            run()
        self.assertTrue(any('cancel' in (payload or {}).get('command', '') for _, _, payload in calls))

    def test_cancelled_request_aborts_without_power_action(self):
        ns, calls, run = self.run_case(transition='cancelled')
        with self.assertRaises(ns['StageError']):
            run()

    def test_long_round_times_out_without_force_stop(self):
        ns, calls, run = self.run_case(limit=90)
        with self.assertRaisesRegex(ns['StageError'], 'five hours'):
            run()
        self.assertFalse(any(path == '/power' for path, _, _ in calls))



class DeploymentCleanupTest(unittest.TestCase):
    def setUp(self):
        self.ns = workflow_functions()
        self.folder = '.networkbay-stage-21-2'
        self.backup = '.networkbay-rollback-21-2'
        self.failed = '.networkbay-failed-21-2'
        self.old = {'.networkbay-' + kind + '-10-1' for kind in ('stage', 'verify', 'failed', 'rollback')}
        self.folder_entry = {'type': 'directory', 'is_symlink': False, 'is_file': False, 'size': 0}
        self.file_entry = {'type': 'file', 'is_symlink': False, 'is_file': True, 'size': 15}
        self.keep = {'data', 'logs', '.networkbay-stage-1-1-copy', '.networkbay-stage-other-1'}
        self.root = {name: self.folder_entry for name in self.keep | self.old | {self.folder, 'Resources'}}
        self.root.update({name: self.file_entry for name in ('Robust.Server', 'Content.Client.zip', 'server_config.toml',
                                                              '.networkbay-stage-9-1')})
        self.root['.networkbay-rollback-9-1'] = dict(self.folder_entry, is_symlink=True)
        self.dirs = {'/': self.root, '/' + self.folder: {name: self.root[name] for name in
                     ('Robust.Server', 'Content.Client.zip', 'Resources')}}
        self.expected = {'Robust.Server': 15, 'Content.Client.zip': 15, 'Resources/one.yml': 4}
        self.state = 'offline'
        self.deleted = []
        self.signals = []

    def listing(self, path):
        return self.dirs[path].copy()

    def api(self, path, method='GET', payload=None, timeout=None):
        if path == '/resources':
            return {'attributes': {'current_state': self.state}}
        if path == '/power':
            signal = payload['signal']
            self.signals.append(signal)
            self.state = 'running' if signal == 'start' else 'offline'
        elif path == '/files/create-folder':
            name = payload['name']
            self.root[name] = self.folder_entry
            self.dirs['/' + name] = {}
        elif path == '/files/rename':
            move, = payload['files']
            src, _, old = move['from'].rpartition('/')
            dst, _, new = move['to'].rpartition('/')
            self.dirs['/' + dst][new] = self.dirs['/' + src].pop(old)
        elif path == '/files/delete':
            self.assertEqual(self.state, 'running')
            self.assertGreaterEqual(self.ns['time'].now, 30)
            self.assertEqual(method, 'POST')
            self.assertIs(payload['permanent'], True)
            for name in payload['paths']:
                self.deleted.append(name)
                del self.root[name.removeprefix('/')]
        elif path != '/files/chmod':
            self.fail('Unexpected API operation: ' + path)

    def promote(self):
        self.ns['promote'](self.api, self.listing, self.folder, self.expected, '21', '2')

    def test_healthy_deploy_keeps_its_rollback_and_prunes_only_owned_directories(self):
        self.promote()
        self.assertEqual(set(self.deleted), {'/' + n for n in self.old | {self.folder, self.failed}})
        self.assertTrue(self.keep | {self.backup, '.networkbay-stage-9-1', '.networkbay-rollback-9-1'} <= self.root.keys())
        self.assertEqual(self.dirs['/' + self.backup].keys(), {'Robust.Server', 'Content.Client.zip', 'Resources'})

    def test_failed_health_check_preserves_all_recovery_folders(self):
        self.ns['time'].sleep = lambda seconds: setattr(self, 'state', 'offline')
        with self.assertRaisesRegex(self.ns['StageError'], 'previous installation was restored'):
            self.promote()
        self.assertEqual(self.deleted, [])
        self.assertTrue(self.old | {self.folder, self.failed, self.backup} <= self.root.keys())

    def test_missing_rollback_payload_skips_cleanup_without_stopping_healthy_server(self):
        del self.root['Content.Client.zip']
        with self.assertRaisesRegex(self.ns['StageError'], 'Deployment passed, but disk cleanup failed'):
            self.promote()
        self.assertEqual(self.deleted, [])
        self.assertEqual(self.signals, ['start'])

    def test_partial_cleanup_is_reported_and_retried_without_rolling_back(self):
        real_api = self.api
        def partial(path, method='GET', payload=None, timeout=None):
            if path == '/files/delete':
                payload = dict(payload, paths=payload['paths'][:1])
            return real_api(path, method, payload, timeout)
        self.api = partial
        with self.assertRaisesRegex(self.ns['StageError'], 'still lists obsolete'):
            self.promote()
        self.assertEqual(self.signals, ['start'])
        self.ns['prune_deployment_folders'](real_api, self.listing, self.backup, self.root.copy())
        self.assertFalse(self.old & self.root.keys())
        self.assertIn(self.backup, self.root)


if __name__ == '__main__':
    unittest.main()
