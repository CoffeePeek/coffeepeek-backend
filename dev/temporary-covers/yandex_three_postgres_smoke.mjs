import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
const migration = await readFile(process.argv[2], 'utf8');
const steps = [...migration.matchAll(/migrationBuilder\.Sql\("""\n([\s\S]+?)\n\s*"""\);/g)];
assert.equal(steps.length, 2);
// Existing schema-upgrade tests execute GenerateScript through ExecuteSqlRaw (composite format).
for (const [,sql] of steps) assert.doesNotMatch(sql, /[{}]/);
const { PGlite } = await import(process.env.PGLITE_MODULE || '@electric-sql/pglite');
const db = new PGlite();
const id = n => '11111111-0000-0000-0000-'+n.toString(16).padStart(12,'0');
const reviewedBy = id(999);
const url = 'https://yandex.by/maps/org/sample/123456/';
const attach = (batch, shop, assets, revision = 2, branch = url) => db.query(
  'SELECT public.coffeepeek_attach_yandex_shop_photo_set($1,$2,$3,$4,$5) AS result',
  [batch,id(shop),revision,assets,branch]).then(result => result.rows[0].result);
const withdraw = batch => db.query(
  'SELECT public.coffeepeek_withdraw_yandex_shop_photo_batch($1,$2) AS result',[batch,reviewedBy])
  .then(result => result.rows[0].result);
const status = (batch,shop) => db.query(
  'SELECT * FROM public."YandexShopPhotoImportStatus" WHERE "BatchId" = $1 AND "ShopId" = $2 ORDER BY "Position"',
  [batch,id(shop)]).then(result => result.rows);
let counter = 100;
async function claims(batch, shop, count = 3, expires = '2099-12-01Z') {
  await db.query('INSERT INTO public."YandexShopPhotoImportBatches" VALUES ($1,$2,now()) ON CONFLICT DO NOTHING',
    [batch,reviewedBy]);
  const ids = [];
  for (let pos = 1; pos <= count; pos++) {
    const n = ++counter;
    const asset = id(n + 1000);
    ids.push(asset);
    await db.query(String.raw`
      INSERT INTO public."YandexShopPhotoImportGrants"
         ("BatchId","ShopId","Position","Source","SourceUrl","AssetId","Sha256","Credit","EvidenceId",
          "WrittenPermissionForWeb","WrittenPermissionForApp","ValidUntilUtc","ExpiresAtUtc")
      VALUES ($1,$2,$3,'yandex_maps',$4,$5,$6,'Test author','private proof',true,true,'2099-12-31Z',$7)`,
      [batch,id(shop),pos,url,asset,n.toString(16).padStart(64,'0'),expires]);
  }
  return ids;
}
try {
  // Minimal deployed-schema contract from ShopsDbContextModelSnapshot. Local synthetic WASM database only.
  await db.exec(String.raw`
    CREATE TABLE public."Shops" ("Id" uuid PRIMARY KEY, "IsHidden" boolean NOT NULL, "Status" integer NOT NULL,
      "ProfileRevision" bigint NOT NULL);
    CREATE TABLE public."ShopPhotos" ("Id" uuid PRIMARY KEY, "CoffeeShopId" uuid REFERENCES public."Shops");
    CREATE TABLE public."CheckIns" ("Id" uuid PRIMARY KEY, "ShopId" uuid REFERENCES public."Shops");
    CREATE TABLE public."CheckInPhotos" ("Id" uuid PRIMARY KEY, "CanonicalCheckInId" uuid REFERENCES public."CheckIns");`);
  await db.exec(steps[0][1]);
  for (let n = 1; n <= 8; n++) await db.query('INSERT INTO public."Shops" VALUES ($1,$2,0,2)',[id(n),n===4]);
  const batchInsert = 'INSERT INTO public."YandexShopPhotoImportBatches" VALUES ($1,$2,now())';
  await db.query(batchInsert,['A',reviewedBy]);
  await db.query(batchInsert,['a'+'_.-'.repeat(26)+'7',reviewedBy]); // max 80 ASCII chars
  for (const bad of ['', '.a', 'a+z', 'a\n', 'áz', 'a'.repeat(81)]) {
    await assert.rejects(db.query(batchInsert,[bad,reviewedBy]), {code:'23514'});
  }
  for (const badSha of ['a'.repeat(63), 'a'.repeat(65), 'A'+'a'.repeat(63),
                        'é'+'a'.repeat(63), 'g'+'a'.repeat(63), 'a'.repeat(63)+'\n']) {
    await assert.rejects(db.query(`
      INSERT INTO public."YandexShopPhotoImportGrants"
        ("BatchId","ShopId","Position","Source","SourceUrl","AssetId","Sha256","Credit","EvidenceId",
         "WrittenPermissionForWeb","WrittenPermissionForApp","ValidUntilUtc","ExpiresAtUtc")
      VALUES ('A',$1,1,'yandex_maps',$2,$3,$4,'Test author','private proof',true,true,'2099-12-31Z','2099-12-01Z')
    `,[id(1),url,id(9999),badSha]), {code:'23514'});
  }
  const exact = await claims('exact',1);
  assert.equal(await attach('exact',1,exact,1),'stale_revision');
  assert.equal(await attach('exact',1,[exact[1],exact[0],exact[2]]),'claim_set_mismatch');
  assert.equal(await attach('exact',1,exact,2,'https://yandex.by/maps/org/wrong/1/'),'claim_set_mismatch');
  assert.equal(await attach('exact',1,exact),'attached');
  assert.equal(await attach('exact',1,exact),'already_attached');
  const visible = await status('exact',1);
  assert.deepEqual(visible.map(x=>[x.Position,x.Source,x.DisplayEligible]),[[1,'yandex_maps',true],[2,'yandex_maps',true],[3,'yandex_maps',true]]);
  assert.ok(!('EvidenceId' in visible[0]));
  // Exercise the exact Shops endpoint projection against its migrated schema, including shop scope.
  const endpoint = await readFile('CoffeePeek.ShopsService/Controllers/AdminShopPhotoImportsController.cs', 'utf8');
  const projection = endpoint.match(/SqlQuery<AdminImportedPhoto>\(\$"""([\s\S]*?)"""\)/);
  assert.ok(projection, 'admin receipt projection');
  const list = async shop => (await db.query(projection[1].replace('{id}', '$1'), [id(shop)])).rows;
  assert.deepEqual((await list(1)).map(x => [x.AssetId, x.BatchId, x.Position, x.Source]),
    exact.map((asset, i) => [asset, 'exact', i + 1, 'yandex_maps']));
  assert.deepEqual(Object.keys((await list(1))[0]).sort(),
    ['AssetId','BatchId','DisplayEligible','EndReason','EndedAtUtc','ExpiresAtUtc','Position','Source']);
  assert.deepEqual(await list(2), []);
  const two = await claims('two',2,2);
  assert.equal(await attach('two',2,two),'claim_set_mismatch');
  assert.deepEqual(await status('two',2),[]);
  // Even a direct partial receipt cannot bypass the 3 physical grant references.
  await assert.rejects(db.query('INSERT INTO "YandexShopPhotoImportReceipts" ("BatchId","ShopId","AttachedAtUtc") VALUES ($1,$2,now())',['two',id(2)]), {code:'23503'});
  await assert.rejects(db.query('UPDATE "YandexShopPhotoImportGrants" SET "Credit"=$1 WHERE "AssetId"=$2',['other',exact[0]]));
  const ownerId = id(801);
  await db.query('INSERT INTO public."ShopPhotos" VALUES ($1,$2)',[ownerId,id(3)]);
  const occupied = await claims('occupied',3);
  assert.equal(await attach('occupied',3,occupied),'existing_photo');
  const hidden = await claims('hidden',4);
  assert.equal(await attach('hidden',4,hidden),'not_published');
  const expired = await claims('expired',5,3,'2001-01-01Z');
  assert.equal(await attach('expired',5,expired),'claim_set_mismatch');
  const sameBatchOtherCafe = await claims('exact',7);
  assert.equal(await attach('exact',7,sameBatchOtherCafe),'attached');
  const anotherLiveBatch = await claims('keep',6);
  assert.equal(await attach('keep',6,anotherLiveBatch),'attached');
  await db.query('UPDATE "YandexShopPhotoImportGrants" SET "RevokedAtUtc"=now() WHERE "AssetId"=$1',[anotherLiveBatch[1]]);
  assert.ok((await status('keep',6)).every(row=>!row.DisplayEligible));
  const checkinId = id(803);
  await db.query('INSERT INTO public."CheckIns" VALUES ($1,$2)',[checkinId,id(7)]);
  await db.query('INSERT INTO public."CheckInPhotos" VALUES ($1,$2)',[id(804),checkinId]);
  assert.ok((await status('exact',7)).every(row=>!row.DisplayEligible && row.EndReason==='ordinary_photo'));
  // An ordinary photo cannot be removed by a batch command; the unaffected other batch remains recorded.
  assert.equal(await withdraw('exact'),3);
  assert.equal(await withdraw('exact'),0);
  assert.ok((await list(1)).every(x => !x.DisplayEligible && x.EndedAtUtc && x.EndReason));
  assert.equal(await attach('exact',1,exact),'batch_unavailable');
  assert.equal((await db.query('SELECT count(*)::int AS n FROM public."ShopPhotos"')).rows[0].n,1);
  assert.equal((await db.query('SELECT count(*)::int AS n FROM public."CheckInPhotos"')).rows[0].n,1);
  assert.equal((await status('keep',6)).length,3);
  const late = await claims('late',8);
  assert.equal(await attach('late',8,late),'attached');
  await db.query('INSERT INTO public."ShopPhotos" VALUES ($1,$2)',[id(805),id(8)]);
  await db.query('DELETE FROM public."ShopPhotos" WHERE "Id"=$1',[id(805)]);
  assert.ok((await status('late',8)).every(row=>!row.DisplayEligible && row.EndReason==='ordinary_photo'));
  assert.equal(await attach('late',8,late),'ended');
  await db.exec(steps[1][1]);
  assert.equal((await db.query('SELECT count(*)::int AS n FROM public."ShopPhotos"')).rows[0].n,1);
  assert.equal((await db.query('SELECT count(*)::int AS n FROM public."CheckInPhotos"')).rows[0].n,1);
  console.log('PostgreSQL WASM smoke passed: migration up/down, 3-or-0, rights, expiry, retry, owner/check-in priority and batch withdrawal');
} finally {
  await db.close();
}