# Editorial collections API (backend/admin contract)

Implemented under `/api/admin/editorial-collections` (Moderator policy) and `/api/v1/editorial-collections` (anonymous read). JSON uses camelCase. Envelopes follow `Response<T>`.

- GET admin list: `query`, `status`, `scope`, `cityId`, `page=1`, `pageSize=20`; returns `{items,totalItems,currentPage,pageSize,totalPages}`.
- GET admin `/{id}`: editor identity (`id,slug,status,revision,draftRevisionId,publishedRevisionId,hasUnpublishedChanges,createdAtUtc,updatedAtUtc,updatedBy`) plus `draft` and nullable `published` revisions.
- POST create: `{requestId,draft}`. PUT `/{id}`: `{requestId,expectedRevision,draft}`. Responses are full editor DTOs.
- Draft: `{titleRu,titleBe?,descriptionRu?,descriptionBe?,scope:'City'|'Global',cityId?,sortOrder,items:[{shopId,noteRu?,noteBe?}],coverUpload?,removeCover:false}`. `coverUpload` uses `{photoId,storageKey,contentType,sizeBytes?}`; no upload preserves the current cover; `removeCover` clears it.
- Revision: `{id,number,titleRu,titleBe,descriptionRu,descriptionBe,scope,cityId,cityName,sortOrder,cover,items,visibleShopCount,totalShopCount,createdAtUtc}`. Items include current `slug,name,address,cityId,cityName,available,unavailableReason` and both notes.
- Cover: `{photoId,url,thumbnailUrl,sourceUrl?}`. Source is admin-only. Admin proxy `/api/admin/editorial-collections/{id}/cover/{photoId}?variant=card|thumbnail|source`; public proxy `/api/v1/editorial-collections/{slug}/cover/{photoId}?variant=card|thumbnail` requires currently published reference.
- POST `/{id}/publish`: `{expectedRevision,revisionId,requestId}`. POST `/{id}/hide` or `/show`: `{expectedRevision,requestId}`. Responses are fresh editor DTOs. Show restores existing published revision, never draft.
- GET `/{id}/history`: array of `{id,action,actorId,actorName:null,createdAtUtc,revision,fromRevisionId,toRevisionId}`.
- GET `/shop-options?query=&cityId=&cursor=&limit=20`: `{items,nextCursor}` of public candidates `{shopId,slug,name,address,cityId,cityName,coverUrl}`.
- GET `/{id}/preview?revisionId=`: protected revision detail; defaults to draft.
- Public GET list: `citySlug`, `includeGlobal=true`, `limit=2`, `cursor`; returns `{items,nextCursor}`. No city means global-only. Sorting: sortOrder, City before Global, stable ID.
- Public GET `/{slug}?limit=20&locale=ru|be`: summary plus first `items` page and `nextCursor`. `/{slug}/items` returns `{items,nextCursor}`.
- Public summary: `{id,slug,canonicalPath,title,description,scope,cityId,cityName,sortOrder,cover,visibleShopCount,publishedRevisionId,publishedAtUtc}`. Public shop items reuse current card data (`address,name,coverPhoto,rating,checkInCount,isOpen,cityName,streetAddress,note`), never personal favorite flags.
- All admin writes require nonempty requestId and compare expectedRevision. Conflict response has `errorCode='REVISION_CONFLICT'` and `data:{revision:<current root revision>}`; idempotent repeats return original result. Reusing an operation ID for a different payload yields conflict.

Private/default/user collections are unchanged. Metadata responses are no-store. Staff deletion has no cascade ownership. Missing/unavailable shops remain as labeled placeholders in admin drafts and are omitted publicly.

## Cover upload and crop

Save the first draft to obtain a collection ID, then reserve a new cover with
`POST /api/photos/editorial-collection-cover/{collectionId}`. This route requires
Admin or Moderator, and accepts exactly one item:

```json
[{"fileName":"cover.jpg","contentType":"image/jpeg","sizeBytes":120000,"requestId":"893d4121-91bd-4ed1-bb0c-690df01ab1cc","crop":{"x":0,"y":0.25,"width":1,"height":0.5}}]
```

`crop` is optional. Its coordinates are fractions of the normalized source image;
the selected pixel rectangle must have a 3:2 aspect ratio. Without a crop, Media
uses the centered 3:2 rectangle. Normalize orientation and resize the original to
at most 1280 pixels on either side and 1 MiB before uploading. JPEG, PNG and WebP
are accepted; Media decodes and validates the actual bytes at attachment time.
The example crop is 3:2 for a 900×1200 source.

The standard response contains `data:[{photoId,uploadUrl,storageKey}]`. PUT the
unchanged normalized source to `uploadUrl` with `Content-Type` matching the
reservation and `x-amz-tagging: is_permanent=False`. The signed URL expires in
600 seconds. Pass `{storageKey,photoId}` as the draft's `coverUpload`; additional
client file metadata is optional and is never trusted as validated metadata.
Only the moderator who reserved the upload can attach it, and only to its
reserved collection. A retry of that attachment returns the same immutable cover.
Keep the nonempty upload `requestId` across failed/lost reservation POSTs and
PUT retries. Repeating the same pending reservation refreshes its signed URL
with the same photo ID and storage key. Changing its metadata/crop with the same
request ID returns 409. An attached/expired reservation also returns 409; retry
the draft command after an uncertain save, or start a new upload intent for a
new source/crop. Reservation IDs are scoped to staff actor and collection.

Media retains the original source and creates JPEG card and thumbnail images
with a 3:2 aspect ratio, bounded to 1200 and 360 pixels wide respectively. It never
enlarges a usable crop. Preview and recrop use the protected admin `sourceUrl`;
fetch it through the authenticated HTTP client as a blob/object URL. For a recrop,
reserve a new upload from that source so the published revision keeps its existing
cover until publication. Public cover routes expose only card and thumbnail.
All cover objects remain in the private check-in bucket; neither source storage
keys nor protected URLs grant anonymous storage access.

## Media ownership and recovery

Editorial objects use the dedicated `editorial-covers/` prefix and
`OwnerType=EditorialCollection`, with the collection ID as owner. The staff actor
is retained separately for upload authorization without an Account foreign key.
There is no service user account, staff-deletion cascade, or reuse of personal
saved-collection covers. Existing personal-photo lifecycle events cannot delete
or retire these service-owned assets.

Claiming seals private source/card/thumbnail objects but leaves them temporary.
Only `EditorialCollectionCoverAttachedEvent`, sent through the Shops outbox after
the draft transaction commits, confirms permanence. An hourly bounded cleanup
rechecks pending/deleted reservations after a 24-hour grace period, extended by
an attachment retry. The trusted Shops reference endpoint returns 204 while
**any saved revision** references that photo, including an older published
revision, and 404 when none does. A referenced pending upload is confirmed;
an abandoned upload and its variants are removed. A timeout, server error or
unavailable reference authority defers deletion. Hidden collections and saved
revision history retain their assets; no hard-delete operation is part of this
version.

Deploy the additive Media migration before the new service binaries, then run
the normal MinIO private-bucket readiness checks. The existing read-only
`coffeepeek.checkins/*` policy already includes editorial objects. The Media
migration rollback refuses to remove uploader/crop metadata while editorial
bindings exist. No migration or operator task should change existing personal
cover metadata or make the private bucket public.
