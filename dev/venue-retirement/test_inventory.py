import unittest
from unittest.mock import patch

import inventory


class InventoryTests(unittest.TestCase):
    def test_unknown_not_empty(self):
        counts = inventory.bus_counts({'wolverine_incoming_envelopes': '0'})
        self.assertEqual(0, counts['incoming_envelopes'])
        self.assertIsNone(counts['outgoing_envelopes'])
        self.assertIsNone(counts['dead_letters'])
        for invalid in [[], [{}], [{'name': 'queue', 'messages_ready': None,
                                   'messages_unacknowledged': 0}]]:
            with self.assertRaises((ValueError, KeyError)):
                inventory.rabbit_counts(invalid)

    def test_aggregate_only(self):
        rows = [{'name': 'import-candidate-published', 'messages_ready': 1,
                 'messages_unacknowledged': 2},
                {'name': 'private-other', 'messages_ready': 3,
                 'messages_unacknowledged': 0}]
        self.assertEqual(dict(queues=2, ready=4, unacked=2, legacy_queues=1,
                              legacy_ready=1, legacy_unacked=2), inventory.rabbit_counts(rows))

    @patch('inventory.service', return_value='a' * 64)
    @patch('inventory.call', return_value='test:sha-' + 'b' * 40)
    def test_refusal_on_wrong_revision(self, call, service):
        with self.assertRaises(ValueError):
            inventory.check_revision('x;bad')
        call.assert_not_called()
        with self.assertRaises(ValueError):
            inventory.check_revision('a' * 40)
        inventory.check_revision('b' * 40)

    @patch('inventory.check_revision')
    @patch('inventory.inspect', return_value={})
    @patch('inventory.service', return_value='a' * 64)
    @patch('inventory.call', return_value='not-json')
    def test_unavailable_broker(self, *_):
        self.assertIsNone(inventory.report('a' * 40)['rabbit'])

    @patch('inventory.call', return_value='')
    def test_read_only(self, call):
        with patch.object(inventory, 'pg', 'dummy', create=True):
            inventory.db('cpmoderationdb', 'SELECT 1;')
        sql = call.call_args.args[1]
        self.assertIn('READ ONLY;', sql)
        self.assertTrue(sql.endswith('ROLLBACK;'))


if __name__ == '__main__':
    unittest.main()
