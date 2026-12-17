import os
from pathlib import Path
import sys
import unittest

REPO=Path(__file__).resolve().parents[2]
sys.path.insert(0,str(REPO/'dev/photo-variants'))
import test_photo_deployment_recovery as existing

class ActiveS3Tests(existing.BackupScriptTests):
    # This subclass tests routing/failure behavior; payload/hash logic has separate non-network tests.
    def setUp(self):
        super().setUp()
        self.add_env('STORAGE_PROVIDER=s3\nS3_ENDPOINT=https://storage-1512.s3hoster.by\nS3_REGION=us-east-1\nS3_BACKUP_ACCESS_KEY=OPS_TEST_KEY\nS3_BACKUP_SECRET_KEY=OPS_TEST_SECRET\n')
        self.stub('python3','''if [[ "$1" == *s3-backup-metadata.py ]]; then
  if [[ "$2" == provider-check ]]; then echo provider-check >> "$TEST_LOG"; exit 0; fi
  if [[ "${TEST_FAILURE:-}" == metadata ]]; then exit 48; fi
  [[ "$S3_ENDPOINT" == https://storage-1512.s3hoster.by && "$S3_BACKUP_ACCESS_KEY" == OPS_TEST_KEY ]]
  echo metadata >> "$TEST_LOG"
  while [[ "$1" != --manifest ]]; do shift; done
  printf '{}' > "$2"
else
  exec "$TEST_PYTHON" "$@"
fi''')
        self.stub('mc','''case "$*" in
  "alias set source https://storage-1512.s3hoster.by "*) echo alias-s3 >> "$TEST_LOG" ;;
  "admin cluster bucket export source/"*)
    bucket="${!#}"; bucket="${bucket#source/}"
    [[ "$bucket" == coffeepeek.shops || "$bucket" == coffeepeek.avatars || "$bucket" == coffeepeek.checkins || "$bucket" == coffeepeek.checkin-variants ]]
    echo "metadata-export $bucket" >> "$TEST_LOG"
    if [[ "${TEST_FAILURE:-}" == metadata-export ]]; then exit 49; fi
    printf zip > bucket.zip
    ;;
  "mirror --quiet --retry --max-workers 4 source/"*)
    echo mirror >> "$TEST_LOG"
    target="${!#}"; mkdir -p "$target"; printf bytes > "$target/photo.png"
    ;;
  *) exit 50 ;;
esac''')
        self.stub('docker',r'''case "$*" in
  "compose exec -T postgres sh -ec "*) echo "dump ${!#}" >> "$TEST_LOG"; printf PGDMP ;;
  "compose exec -T postgres pg_restore --list") test "$(cat)" = PGDMP ;;
  "compose ps -q minio") if [[ "${TEST_NO_MINIO:-}" != 1 ]]; then echo minio-container; fi ;;
  "inspect --format "*) echo sha256:test-minio ;;
  "compose run "*)
    [[ "$*" == *"-e S3_BACKUP_ACCESS_KEY -e S3_BACKUP_SECRET_KEY"* ]]
    body="${!#}"
    while [[ "$1" != --volume ]]; do shift; done
    target="${2%:/backup}"
    body="${body//\/backup/$target}"
    /bin/sh -ec "$body"
    ;;
  *) exit 51 ;;
esac''')
        self.stub('restic','''case "$*" in
  "cat config") exit 0 ;;
  "backup --json --tag coffeepeek-production databases config objects image-tag")
    test "$(cat config/storage-provider)" = s3
    test -s objects/object-metadata.json
    for bucket in coffeepeek.shops coffeepeek.avatars coffeepeek.checkins coffeepeek.checkin-variants; do
      test -s "objects/$bucket/photo.png"
      test -s "objects/bucket-metadata/$bucket/bucket.zip"
    done
    echo offsite >> "$TEST_LOG"
    printf '%s\\n' '{"message_type":"summary","snapshot_id":"12345678"}'
    ;;
  *) exit 52 ;;
esac''')
    def add_env(self,value):
        with (self.deploy/'.env').open('a') as output:output.write(value)
    def test_s3_routes_active_source_and_captures_four_scoped_exports(self):
        result=self.run_script('backup-production.sh',TEST_NO_MINIO='1')
        self.assertEqual(0,result.returncode,result.stdout+result.stderr)
        events=self.log.read_text().splitlines()
        self.assertIn('alias-s3',events)
        self.assertEqual(4,sum(x.startswith('metadata-export ') for x in events))
        self.assertEqual(4,events.count('mirror'))
        self.assertLess(events.index('metadata'),events.index('offsite'))
        self.assertFalse(list(self.root.glob('coffeepeek-backup.*')))
        self.assertNotIn('OPS_TEST_SECRET',result.stdout+result.stderr)
    def test_s3_missing_backup_identity_never_falls_back_to_media_key(self):
        self.add_env('S3_BACKUP_ACCESS_KEY=\nS3_BACKUP_SECRET_KEY=\nS3_ACCESS_KEY=MEDIA_KEY\nS3_SECRET_KEY=MEDIA_SECRET\n')
        result=self.run_script('backup-production.sh')
        self.assertNotEqual(0,result.returncode)
        self.assertFalse(self.log.exists())
    def test_s3_metadata_or_export_failure_does_not_publish_snapshot(self):
        for failure in ('metadata','metadata-export'):
            with self.subTest(failure=failure):
                self.log.unlink(missing_ok=True)
                result=self.run_script('backup-production.sh',TEST_FAILURE=failure)
                self.assertNotEqual(0,result.returncode)
                self.assertNotIn('offsite',self.log.read_text())
                self.assertFalse(list(self.root.glob('coffeepeek-backup.*')))
    # Parent cases cover legacy layout; do not run them against intentionally different S3 stubs.
    test_offsite_publish_follows_all_database_and_object_captures = None
    test_capture_failure_does_not_publish_partial_snapshot = None
    test_rehearsal_imports_each_database_and_cleans_up = None

if __name__=='__main__':unittest.main()
