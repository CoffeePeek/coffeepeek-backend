# Вырезки пачек кофе: #390 и #391

## Границы и состояние

Обработка реализована отдельно от приватных фотографий чекинов. Оригиналы `coffees/{sha256}.{ext}` и MediaPhotoId сохраняются. Новые additive-миграции: Media `AddCoffeeCutoutJobs`, Shops `AddCoffeeCutoutProjection`. Миграции применяются штатным процессом перед запуском соответствующей новой версии сервиса. Production-прогон не выполнялся.

Media владеет очередью, исходником и результатом. CoffeeCatalog владеет таблицей `CoffeePhotoCutouts`, ключ `(MediaPhotoId, RecipeVersion)`. Результат хранится независимо от `CoffeeProductPhoto`: событие может прийти до импорта привязки и будет использовано после её появления. Отдельная таблица предотвращает потерю результата и дублирование состояния на нескольких товарах с общим фото; индивидуальные строки CoffeeProductPhoto не переписываются.

Публичная полка использует основное фото по `SourceKey`, `SortIndex`, `Id` и его вырезку, если она Ready. Готовая вырезка второстепенной картинки (например, зерна или информационной карточки) не подменяет главное изображение. Если вырезки главного фото нет, presentation=card. Алгоритм сегментации выделяет объект, но не является классификатором «пачка/зерно/логотип».

## Обработка

1. `/internal/coffee-photos` сохраняет оригинал и идемпотентно ставит задание. Повторная загрузка восстанавливает недостающую задачу, но не сбрасывает Ready/Fallback. Импорт ожидает только сохранение задания, не ML. Коллектор уже обращается к этому endpoint для фото каждого нового запуска; его per-run cache сохраняет дедупликацию внутри снимка.
2. Media worker забирает задания через `FOR UPDATE SKIP LOCKED` и lease с fencing token. По умолчанию worker **выключен**. Конкурентность по умолчанию 1, допустимо 1..4; максимум попыток по умолчанию 3. После timeout/временного сбоя — exponential retry; после исчерпания — Failed. Истёкший lease последней попытки также восстанавливается и завершается, а старый worker не может опубликовать результат.
3. Подтверждённый исходник читается только из bucket Shop, OwnerType=Coffee. Ограничения: 8 MiB с проверкой во время streaming, 16 MP до декодирования; проверяется SHA-256 исходника. Анимации отклоняются в fallback. EXIF orientation нормализуется, рабочий размер ограничен 1200 px.
4. Значимый существующий alpha идёт через trim без модели. Непрозрачный исходник отправляется байтами PNG в приватный CPU-сегментатор, который возвращает маску. Произвольные URL и storage credentials сегментатор не принимает. Обе стороны ограничивают размер запросов/ответов; редиректы выключены.
5. Quality gates: площадь ML-маски 12..92%, доля неоднозначных пикселей <=35%, основной связный компонент >=95% маски, проверка обрезки по всем четырём границам. Для уже прозрачных исходников ограничение площади 12..92% не применяется. К результату добавляется прозрачный padding, экспортируется WebP до 600 px и повторно проверяется декодирование/alpha. Брак не сохраняется. `QualityScore` — эвристическая оценка маски, а не confidence модели.
6. Объект: `coffees/cutouts/v{recipe}/{sourceSha256}/{artifactSha256}.webp`. Ключ immutable, одинаковые оригиналы и повторные импорты не создают новую работу. Изменение модели/порогов/формата требует повышения RecipeVersion. Оригинал не удаляется. Неиспользованные валидные артефакты после потери lease и старые recipe автоматически не удаляются.
7. Результат и `CoffeeCutoutCompletedEvent` сохраняются в одной транзакции durable outbox. В Shops зарегистрирован и сгенерирован Wolverine consumer. Повтор события безопасен; более старый timestamp той же версии не заменяет свежий результат; другой source key не применяется. В публичной проекции используется текущая recipe и совпадающий source key.

Pending/Processing/RetryScheduled не дают публичную вырезку. Ready даёт cutout; Fallback и Failed оставляют исходное фото. Готовность изображения не меняет порядок пачек и `shelfVersion`. Freshness учитывает timestamp результатов обработки.

## CPU-сегментатор

Реализация: `dev/coffee-cutout/server.py`, rembg 2.0.67, CPU ONNX u2netp. Все проверенные Python-зависимости закреплены в `requirements.lock.txt`, включая onnxruntime; модель скачивается и проверяется rembg при сборке, не при каждом запросе. Проверенный SHA-256 u2netp: `309c8469258dda742793dce0ebea8e6dd393174f89934733ecc8b14c76f4ddd8`.

Источники и условия использования: [rembg](https://github.com/danielgatis/rembg), [U²-Net](https://github.com/xuebinqin/U-2-Net). Модель и inference выполняются локально, внешняя платная генерация не используется.

Контейнер запускается non-root, с read-only filesystem и writable tmpfs. Модель доступна на чтение этому пользователю. Локальный compose ограничивает память 1 GiB и CPU=1; `/health` становится доступен после загрузки модели. Холодный старт может занять десятки секунд. Перед включением worker дождаться healthy. В тесте прогретый процесс занимал около 410 MiB; это наблюдение на небольшой выборке, не нагрузочный SLO.

Для локального Media, работающего на хосте:

```bash
export COFFEE_CUTOUT_TOKEN="$(openssl rand -hex 24)"
docker compose -f dev/coffee-cutout/compose.yml up -d --build --wait
export CoffeeCutoutOptions__Enabled=true
export CoffeeCutoutOptions__SegmenterEndpoint=http://127.0.0.1:18099
export CoffeeCutoutOptions__SegmenterToken="$COFFEE_CUTOUT_TOKEN"
export CoffeeCutoutOptions__Concurrency=1
```

Настройки передаются при локальном запуске Media. В production compose (`deploy/docker-compose.yml`) сервис `coffee-cutout` подключён в изолированной внутренней сети `coffee-cutout` без опубликованных портов, образ собирается и публикуется в CI (`coffeepeek.coffee-cutout`), `ensure-secrets.sh` автоматически генерирует `COFFEE_CUTOUT_TOKEN`, а `media` запускается с `COFFEE_CUTOUT_ENABLED=true` по умолчанию (можно отключить в `deploy/.env`).

## Управляемый backfill

Внутренние endpoints закрыты `X-Gateway-Auth` с текущим `GatewayAuth__SecretKey`; они не публикуются Gateway. Следующие команды — примеры для локального Media (`5025`), не действия на проде.

**Dry-run / инвентаризация без записей:**

```bash
curl --fail -H "X-Gateway-Auth: $GatewayAuth__SecretKey" \
  'http://127.0.0.1:5025/internal/coffee-cutouts/inventory?limit=25'
```

Ответ — страница `MediaPhotoId`, `SourceKey`, `ProductIds`. Следующая страница: `afterPhotoId` последнего элемента. Отбор в Shops: Published + InStock + публичный slug; все связанные каталожные фотографии, уникальные по подтверждённому MediaPhotoId. Исходный продукт не дублируется из-за нескольких вариантов фасовки. Прогон считает товары и уникальные фото отдельно.

**Создание:** `POST /internal/coffee-cutouts/runs?batchSize=25` (1..100). Новый run всегда paused. Дальше:

| Операция | Endpoint |
| --- | --- |
| Статус и причины fallback/failed | `GET /internal/coffee-cutouts/runs/{id}` |
| Разрешить обработку | `POST /internal/coffee-cutouts/runs/{id}/resume` |
| Поставить одну ограниченную партию | `POST /internal/coffee-cutouts/runs/{id}/advance` |
| Пауза | `POST /internal/coffee-cutouts/runs/{id}/pause` |
| Отмена | `POST /internal/coffee-cutouts/runs/{id}/cancel` |
| Повторить Failed | `POST /internal/coffee-cutouts/runs/{id}/retry-failed` |

`advance` вызывается явно для каждой следующей партии; прогон сам не сканирует весь каталог. Чекпоинт и привязки заданий сохраняются одной транзакцией. Outstanding archive jobs ограничены 200 на run; при заполненной очереди advance не двигает checkpoint. Повтор advance продолжает после checkpoint; новый run переиспользует уже готовые задания. Обычный импорт имеет приоритет и может обработать фото, также включённое в paused backfill.

Пауза/отмена запрещают взятие новых заданий только этого архива; уже выполняющиеся задачи завершаются. Отмена не удаляет общие артефакты и не прерывает задачи обычного импорта. Failed повторяется только явно после исправления временной причины; Fallback качества бесконечно не повторяется. Если Media не знает фото из Shops, увеличивается MissingPhotos и run не объявляется Complete: восстановить исходник/импорт и создать новый прогон.

Статус содержит `Products`, `UniquePhotos`, текущие Pending/Processing/RetryScheduled/Ready/Fallback/Failed и FailureReasons. Complete=true только после окончания сканирования, отсутствия MissingPhotos/Failed и завершения всех задач в Ready/Fallback. Это подтверждает Media-обработку; доставку проекции в Shops дополнительно проверить через публичную полку.

Сначала маленький canary на реальных обжарщиках и визуальная проверка, затем расширение прогонов. Для остановки обработки: pause/cancel run; для полной остановки worker — Enabled=false при следующем запуске Media. API остаётся работоспособным с исходными изображениями.

## Проверки и калибровка

Локальный прогон 10 декабря 2026 на 9 каталожных изображениях Spiritus, Tasty Coffee, Welder Catherine: 8 Ready, 1 Fallback (`fragmented_mask`, информационная карточка). Шесть изображений прошли transparent fast-path, две непрозрачные пачки — ML; третье ML-изображение корректно отклонено. Оригиналы и восемь результатов просмотрены визуально. Это небольшая выборка, доля 8/9 не является прогнозом для всего каталога. Пороги recipe v1 сохранены после проверки; основной кадр не подменяется вспомогательной галерейной картинкой.

Автотесты покрывают mask gates/alpha, upload enqueue, source digest, artifact-before-Ready, dedup/lease/retry, pause/resume/checkpoint, повторный run, transactional outbox, projection-before-binding/старые события, InStock inventory и неизменность shelfVersion. PostgreSQL gates добавлены в CI, Python protocol tests запускаются без модели. Реальный ML gate включается явно:

```bash
COFFEEPEEK_CUTOUT_ENDPOINT=http://127.0.0.1:18099 \
COFFEEPEEK_CUTOUT_TOKEN="$COFFEE_CUTOUT_TOKEN" \
COFFEEPEEK_CUTOUT_SAMPLE_DIR=/absolute/path/to/sample \
dotnet test CoffeePeek.MediaService.Tests -c Release \
  --filter FullyQualifiedName~CoffeeCutoutRealModelTests
```

Гейт сохраняет WebP и `results/report.json`; папка исходников должна содержать только тестируемые изображения. Исходные публичные фото и локальные артефакты в репозиторий не добавляются.
