import hashlib
import importlib.util
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import zipfile

MODULE = Path(__file__).resolve().parents[2] / 'deploy/scripts/s3-backup-metadata.py'
spec = importlib.util.spec_from_file_location('backup_metadata', MODULE)
b = importlib.util.module_from_spec(spec); spec.loader.exec_module(b)

class Source:
    endpoint = 'https://storage-1512.s3hoster.by'
    def __init__(self):
        self.body=b'actual image payload'
        self.key='folder/image.png'
        self.meta={'content-type':'image/png','content-disposition':'inline; filename="two  spaces.png"'}
        self.custom={'description':'two  spaces'}
        self.tag={'is_permanent':'False','example':'a b+c'}
        self.inventory_calls=0
        self.drift_inventory=False
        self.drift_tags=False
        self.tags_calls=0
    def list(self,bucket):
        self.inventory_calls+=1
        objects={}
        if bucket==b.BUCKETS[0]:
            objects[self.key]={'size':len(self.body),'etag':'"etag"','lastModified':'2026-12-04'}
            if self.drift_inventory and self.inventory_calls>4:
                objects['new.png']={'size':1,'etag':'new','lastModified':'later'}
        return {'objects':objects}
    def head(self,bucket,key):
        return {'size':len(self.body),'etag':'"etag"','metadata':dict(self.meta),'userMetadata':dict(self.custom)}
    def tags(self,bucket,key):
        self.tags_calls+=1
        if self.drift_tags and self.tags_calls>2:return {'is_permanent':'true'}
        return dict(self.tag)
    def digest(self,bucket,key,expected):
        return {'sha256':hashlib.sha256(self.body).hexdigest(),'bytes':len(self.body)}

class MetadataTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name);self.output=self.root/'object-metadata.json'
        self.source=Source()
        for bucket in b.BUCKETS:
            (self.root/bucket).mkdir()
            metadata=self.root/'bucket-metadata'/bucket
            metadata.mkdir(parents=True)
            with zipfile.ZipFile(metadata/'bucket.zip','w') as archive:
                archive.writestr('metadata.json',json.dumps({'bucket':bucket}))
        path=self.root/b.BUCKETS[0]/self.source.key
        path.parent.mkdir();path.write_bytes(self.source.body)
    def capture(self):return b.capture(self.root,self.output,self.source,2)
    def test_roundtrip_preserves_exact_metadata_tags_and_payload(self):
        self.assertEqual({'verifiedObjects':1,'verifiedBytes':len(self.source.body)},self.capture())
        record=json.loads(self.output.read_text())['objects'][0]
        self.assertEqual(self.source.meta,record['head']['metadata'])
        self.assertEqual(self.source.custom,record['head']['userMetadata'])
        self.assertEqual(self.source.tag,record['tags'])
        self.assertEqual(0o600,self.output.stat().st_mode&0o777)
        self.assertEqual(1,b.verify_local(self.root,self.output)['verifiedObjects'])
    def test_wrong_local_bytes_fail_before_manifest_publish(self):
        (self.root/b.BUCKETS[0]/self.source.key).write_bytes(b'different payload')
        with self.assertRaises(b.SafeFailure):self.capture()
        self.assertFalse(self.output.exists())
    def test_tag_only_drift_fails_final_pass(self):
        self.source.drift_tags=True
        with self.assertRaises(b.SafeFailure):self.capture()
        self.assertFalse(self.output.exists())
    def test_inventory_change_fails_final_pass(self):
        self.source.drift_inventory=True
        with self.assertRaises(b.SafeFailure):self.capture()
        self.assertFalse(self.output.exists())
    def test_extra_local_file_fails_instead_of_resurrecting_deleted_object(self):
        (self.root/b.BUCKETS[0]/'orphan.png').write_bytes(b'orphan')
        with self.assertRaises(b.SafeFailure):self.capture()
    def test_symlink_and_nonportable_keys_are_refused(self):
        link=self.root/b.BUCKETS[0]/'link.png'
        link.symlink_to(self.root/b.BUCKETS[0]/self.source.key)
        with self.assertRaises(b.SafeFailure):self.capture()
        for key in ('../escape','a//b','/absolute','a/./b'):
            with self.subTest(key=key),self.assertRaises(b.SafeFailure):b.object_file(self.root,b.BUCKETS[0],key)
    def test_corrupted_restored_payload_is_detected(self):
        self.capture()
        (self.root/b.BUCKETS[0]/self.source.key).write_bytes(b'changed')
        with self.assertRaises(b.SafeFailure):b.verify_local(self.root,self.output)
    def test_archive_tampering_is_detected(self):
        self.capture()
        metadata=self.root/'bucket-metadata'/b.BUCKETS[0]/'bucket.zip'
        metadata.write_bytes(b'not a zip')
        with self.assertRaises(b.SafeFailure):b.verify_local(self.root,self.output)
    def test_manifest_is_never_overwritten(self):
        self.capture();before=self.output.read_bytes()
        with self.assertRaises(b.SafeFailure):self.capture()
        self.assertEqual(before,self.output.read_bytes())
    def test_running_media_provider_must_match_backup_source(self):
        observed={'State':{'Running':True},'Config':{'Labels':{'com.docker.compose.project':'coffeepeek','com.docker.compose.service':'media'},
            'Env':['MinIOOptions__Endpoint=https://storage-1512.s3hoster.by','SOME_SECRET=never-output']}}
        with patch.object(b.subprocess,'check_output',side_effect=['a'*64,json.dumps([observed]).encode()]):
            self.assertEqual({'runtimeProviderConfirmed':'s3'},b.provider_check('s3',Source.endpoint))
        with patch.object(b.subprocess,'check_output',side_effect=['a'*64,json.dumps([observed]).encode()]):
            with self.assertRaises(b.SafeFailure):b.provider_check('minio',Source.endpoint)
        observed['Config']['Env']=['MinIOOptions__Endpoint=http://minio:9000']
        with patch.object(b.subprocess,'check_output',side_effect=['a'*64,json.dumps([observed]).encode()]):
            with self.assertRaises(b.SafeFailure):b.provider_check('s3',Source.endpoint)
    def test_provider_check_refuses_another_project(self):
        observed={'State':{'Running':True},'Config':{'Labels':{'com.docker.compose.project':'unrelated','com.docker.compose.service':'media'},'Env':[]}}
        with patch.object(b.subprocess,'check_output',side_effect=['a'*64,json.dumps([observed]).encode()]):
            with self.assertRaises(b.SafeFailure):b.provider_check('s3',Source.endpoint)

if __name__=='__main__':unittest.main()
