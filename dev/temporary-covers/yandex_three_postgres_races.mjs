import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
const localSocket = process.env.COFFEEPEEK_YANDEX_TEST_SOCKET;
const workflow = process.env.GITHUB_ACTIONS === 'true' && process.env.COFFEEPEEK_YANDEX_TEST_CI === 'true';
assert.ok(workflow || localSocket?.startsWith('/tmp/coffeepeek-native-test79.'), 'Refusing any database except the disposable test cluster.');
const { Client } = await import(process.env.PG_TEST_MODULE || 'pg').then(m=>m.default ?? m);
const opts = workflow
  ? { host:'127.0.0.1', user:'postgres', database:'coffeepeek_yandex_fixture', port:5432, password:'synthetic-yandex-fixture-only' }
  : { host:localSocket, user:'postgres', database:'postgres', port:55479 };
const DB = new Client(opts), imp = new Client(opts), ordinary = new Client(opts), w = new Client(opts);
const id = n => '11111111-0000-0000-0000-'+n.toString(16).padStart(12,'0');
const url = 'https://yandex.by/maps/org/sample/123456/';
const migration = await readFile(process.argv[2], 'utf8');
const steps = [...migration.matchAll(/migrationBuilder\.Sql\("""\n([\s\S]+?)\n\s*"""\);/g)];
assert.equal(steps.length, 2);
async function blocks(pid) {
  for (let i=0;i<60;i++) {
    const row=(await DB.query('SELECT wait_event_type FROM pg_stat_activity WHERE pid=$1',[pid])).rows[0];
    if (row?.wait_event_type==='Lock') return;
    await new Promise(resolve=>setTimeout(resolve,50));
  }
  assert.fail('Expected blocked statement in the second transaction');
}
const addOwnerPhoto = (cx,photo,shop)=>cx.query('INSERT INTO public."ShopPhotos" VALUES ($1,$2)',[id(photo),id(shop)]);
const yandex = (cx,batch,shop,assets)=>cx.query('SELECT public.coffeepeek_attach_yandex_shop_photo_set($1,$2,2,$3,$4) AS outcome',
  [batch,id(shop),assets,url]).then(x=>x.rows[0].outcome);
const withdraw = (cx,batch)=>cx.query('SELECT public.coffeepeek_withdraw_yandex_shop_photo_batch($1,$2) AS outcome',
  [batch,id(888)]).then(x=>x.rows[0].outcome);
const eligible = (batch,shop)=>DB.query('SELECT count(*)::int AS n FROM public."YandexShopPhotoImportStatus" WHERE "BatchId"=$1 AND "ShopId"=$2 AND "DisplayEligible"',[batch,id(shop)]).then(x=>x.rows[0].n);
async function setup(batch,shop,seed) {
  await DB.query('INSERT INTO public."YandexShopPhotoImportBatches" VALUES ($1,$2,now()) ON CONFLICT DO NOTHING',[batch,id(999)]);
  const assets=[];
  for(let p=1;p<=3;p++){
    let n=seed+p, asset=id(n+1000);
    assets.push(asset);
    await DB.query('INSERT INTO public."YandexShopPhotoImportGrants" VALUES($1,$2,$3,\'yandex_maps\',$4,$5,$6,\'Author\',\'test-evidence\',true,true,\'2099-12-31Z\',\'2099-12-01Z\',NULL)',
      [batch,id(shop),p,url,asset,n.toString(16).padStart(64,'0')]);
  }
  return assets;
}
await Promise.all([DB.connect(),imp.connect(),ordinary.connect(),w.connect()]);
try {
  assert.equal((await DB.query('SELECT to_regclass(\'public."Shops"\') IS NULL AS empty_db')).rows[0].empty_db,true);
  await DB.query('CREATE TABLE public."Shops" ("Id" uuid PRIMARY KEY, "IsHidden" boolean NOT NULL, "Status" integer NOT NULL,"ProfileRevision" bigint NOT NULL); CREATE TABLE public."ShopPhotos" ("Id" uuid PRIMARY KEY,"CoffeeShopId" uuid REFERENCES public."Shops"); CREATE TABLE public."CheckIns" ("Id" uuid PRIMARY KEY,"ShopId" uuid REFERENCES public."Shops"); CREATE TABLE public."CheckInPhotos" ("Id" uuid PRIMARY KEY,"CanonicalCheckInId" uuid REFERENCES public."CheckIns");');
  await DB.query(steps[0][1]);
  for(let n=1;n<=5;n++)await DB.query('INSERT INTO public."Shops" VALUES($1,false,0,2)',[id(n)]);
  // Owner first: import waits, then rejects the now committed ordinary photo.
  const ownerFirst=await setup('owner-first',1,10);
  await ordinary.query('BEGIN');
  await addOwnerPhoto(ordinary,991,1);
  let result=yandex(imp,'owner-first',1,ownerFirst);
  await blocks(imp.processID);
  await ordinary.query('COMMIT');
  assert.equal(await result,'existing_photo');
  assert.equal(await eligible('owner-first',1),0);
  // Import first: ordinary insert waits and permanently supersedes the newly committed import.
  const importFirst=await setup('import-first',2,20);
  await imp.query('BEGIN');
  assert.equal(await yandex(imp,'import-first',2,importFirst),'attached');
  let regular=addOwnerPhoto(ordinary,992,2);
  await blocks(ordinary.processID);
  await imp.query('COMMIT');
  await regular;
  assert.equal(await eligible('import-first',2),0);
  assert.equal((await DB.query('SELECT "EndReason" FROM public."YandexShopPhotoImportReceipts" WHERE "BatchId"=\'import-first\'')).rows[0].EndReason,'ordinary_photo');
  // Different batches competing for the same café can never both attach.
  const first=await setup('one',3,30), second=await setup('two',3,40);
  await imp.query('BEGIN');
  assert.equal(await yandex(imp,'one',3,first),'attached');
  result=yandex(ordinary,'two',3,second);
  await blocks(ordinary.processID);
  await imp.query('COMMIT');
  assert.equal(await result,'already_has_import');
  assert.equal(await eligible('one',3),3);
  assert.equal(await eligible('two',3),0);
  // Batch withdrawal first: a waiting apply cannot revive it.
  const retired=await setup('retired',4,50);
  await w.query('BEGIN');
  assert.equal(await withdraw(w,'retired'),0);
  result=yandex(imp,'retired',4,retired);
  await blocks(imp.processID);
  await w.query('COMMIT');
  assert.equal(await result,'batch_unavailable');
  // Apply first: a waiting withdrawal sees the committed receipt and retires all three.
  const adopted=await setup('adopted',5,60);
  await imp.query('BEGIN');
  assert.equal(await yandex(imp,'adopted',5,adopted),'attached');
  let retiredCount=withdraw(w,'adopted');
  await blocks(w.processID);
  await imp.query('COMMIT');
  assert.equal(await retiredCount,3);
  assert.equal(await eligible('adopted',5),0);
  assert.equal((await DB.query('SELECT count(*)::int AS n FROM public."ShopPhotos"')).rows[0].n,2);
  await DB.query(steps[1][1]);
  console.log('Native PostgreSQL multiconnection smoke: 5 lock order scenarios passed');
} finally {
  await Promise.allSettled([DB.end(),imp.end(),ordinary.end(),w.end()]);
}
