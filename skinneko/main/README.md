# SkinNeko — скины и плащи для NekoCraft

SkinNeko — витрина скинов и плащей для лаунчера **NekoCraft** и GitHub-репозиторий-каталог: **https://wyou25f.github.io/SkinNeko/**.

Лаунчер NekoCraft читает каталог из веток `online`/`offline` этого репозитория, а сайт позволяет смотреть модели в 3D, искать скины по нику и публиковать свои работы прямо из браузера.

## Что умеет сайт

- **Светлая витрина** с каталогом веток `online` и `offline`, фильтром по названию/автору/тегу и переключателем «Скины / Плащи». В каждой ветке — **60 реальных скинов сообщества** с [minecraftskins.net](https://www.minecraftskins.net/) (авторы указаны в карточках; slim и classic, 64×64) и **6 плащей NekoCraft** (Mint Cat, Night Sky, Sakura Bloom, Galaxy Swirl, Creeper Green, Autumn Fox).
- **3D-предпросмотр на WebGL**: вендоренный `skinview3d.bundle.js` (skinview3d 3.4.2 + three.js, MIT) — перспектива, FXAA, анимация Idle, second layer (шляпа, куртка, рукава, штанины), classic/slim, HD-скины и старый формат 64×32. Модель плавно вращается сама в шапке и при наведении на карточку, крутится мышкой или пальцем, двойной клик сбрасывает ракурс. Плащи рендерятся на манекене со спины через `loadCape` (как в игре). Если WebGL недоступен, включается запасной программный canvas-рендер.
- **Поиск игрока (как NameMC)**: введите ник, UUID или вставьте ссылку вида `https://namemc.com/profile/Notch` — сайт покажет 3D-модель, скин, плащ и UUID из официального профиля Mojang (через `playerdb.co`, который проксирует Mojang API с CORS: сам `api.mojang.com` браузер напрямую не пускает). Кнопки «Скачать скин PNG» / «Скачать плащ PNG» сохраняют файл (blob-download), найденное можно сохранить в кабинет NekoID. Сам namemc.com закрыт Cloudflare от сторонних запросов, поэтому данные те же, а ссылка «Открыть на NameMC» ведёт на профиль.
- **Добавление своих скинов и плащей**: загрузка PNG, выбор ветки (`online` / `offline`), названия, модели, тегов и ника. Публикация с сайта идёт через GitHub Contents API с вашим fine-grained PAT и сразу создаёт файл, запись в `catalog.json` и профиль `csl/<ник>.json`. Токен хранится только в браузере (если включить «запомнить»).
- **NekoID** — профиль витрины: регистрация, вход по паролю, личный кабинет со своими скинами и плащами, 3D-превью работ, скачивание, удаление и отправка в публикацию. Пароли хранятся только как PBKDF2-HMAC-SHA256 (150 000 итераций, случайная соль 16 байт) — ни в браузере, ни в репозитории нет открытого пароля.
- **Инструкция CustomSkinLoader** с готовым JSON и копированием ссылок веток.

## Ветки

| Ветка | Для кого | Кто публикует |
|---|---|---|
| `online` | Аккаунты **Microsoft** (online-mode серверы) | Сайт (выбранная ветка), лаунчер с активным Microsoft-аккаунтом |
| `offline` | **Офлайн-аккаунты** (не-Microsoft, offline-mode серверы) | Сайт (выбранная ветка), лаунчер с офлайн-аккаунтом |
| `main` | Витрина GitHub Pages (`index.html`, `app.js`), документация | — |

В каждой ветке `online` / `offline` лежит свой `catalog.json`, папки `skins/`, `capes/` и `csl/`:

```text
online/ (или offline/)
├── catalog.json          # каталог скинов и плащей ветки
├── skins/*.png           # скины 64×64 (classic/slim) или HD
├── capes/*.png           # плащи 64×32 (реальная UV-раскладка Minecraft) или 22×17
├── csl/<ник>.json        # профиль CustomSkinLoader для игрока
└── README.md
```

Лаунчер сам выбирает ветку по активному аккаунту: Microsoft → `online`, офлайн → `offline`. На сайте ветка переключается вручную; при входе по NekoID подставляется ветка, соответствующая режиму профиля.

## Публикация с сайта (GitHub-токен)

1. Создайте **fine-grained personal access token**: GitHub → Settings → Developer settings → Personal access tokens → Fine-grained tokens.
2. Repository access: только `wyou25f/SkinNeko`. Permissions → Repository permissions → **Contents: Read and write**.
3. В разделе «Добавить скин» вставьте токен, выберите PNG, ветку и при желании укажите ник для `csl/<ник>.json`.
4. Нажмите «Опубликовать в SkinNeko». Сайт обновит `skins/…png` (или `capes/…png`), `catalog.json` и профиль игрока. Изменения на сайте появятся после обновления кэша GitHub Pages (обычно меньше минуты).

> Токен отправляется только на `api.github.com` и не хранится на сервере. Включённое «запомнить» сохраняет его в `localStorage` этого браузера — не используйте на чужих компьютерах.

Альтернатива — опубликовать скин из лаунчера NekoCraft: он сам создаёт PR в нужную ветку через GitHub Device Flow.

## NekoID

NekoID на сайте и в лаунчере NekoCraft — общие облачные профили в приватном репозитории [wyou25f/NekoID](https://github.com/wyou25f/NekoID) (`accounts.json`):

- **Облако** — в окне входа/регистрации NekoID или в кабинете (блок «Синхронизация NekoID») укажите GitHub-токен с правом **Contents: Read and write** на приватный `wyou25f/NekoID`. Профили (логин, режим, ник, соль и PBKDF2-хэш пароля) хранятся в `accounts.json`: PBKDF2-HMAC-SHA256, 150 000 итераций, соль 16 байт (32 hex-символа), хэш 32 байта. Аккаунт, созданный в лаунчере, виден на сайте, и наоборот. Файлы кабинета (PNG) остаются в браузере. Токен хранится только в вашем браузере (`localStorage` при «запомнить» или в памяти вкладки).
- **Локально** — без токена NekoID работает в `localStorage` этого браузера; при появлении токена локальные профили досинхронизируются с облаком.

В лаунчере NekoCraft NekoID умеет входить тремя способами: по паролю, через GitHub и через Microsoft; GitHub-сессия лаунчера запрашивает scope `repo`, поэтому после повторного входа может писать в приватный `wyou25f/NekoID` (либо укажите fine-grained PAT в карточке NekoID).

## Видимость скинов в игре (CustomSkinLoader)

Ванильный Minecraft не подгружает скины с GitHub. Чтобы игроки NekoCraft видели скины и плащи друг друга, установите [CustomSkinLoader](https://www.curseforge.com/minecraft/mc-mods/customskinloader) (Forge / Fabric / NeoForge) и укажите API-корень нужной ветки в `CustomSkinLoader.json`:

```json
{
  "loadlist": [
    {
      "name": "SkinNeko",
      "type": "CustomSkinAPI",
      "root": "https://raw.githubusercontent.com/wyou25f/SkinNeko/online/csl/"
    }
  ]
}
```

- Для серверов с `online-mode=true` (Microsoft) — ветка `online`.
- Для серверов с `offline-mode` — ветка `offline`.
- Профиль игрока: `https://raw.githubusercontent.com/wyou25f/SkinNeko/<ветка>/csl/<ник>.json` — обновляется при публикации скина/плаща под этим ником (с сайта или из лаунчера).
- Формат файла — CustomSkinAPI (`username`, `textures.SKIN.url`, `textures.SKIN.metadata.model`, `textures.CAPE.url`).

## Файлы сайта

- `index.html` — разметка и стили (светлая тема, без внешних зависимостей).
- `app.js` — каталог, 3D-витрина и плащи, поиск по нику, NekoID и кабинет, публикация через GitHub API.
- `skinview3d.bundle.js` — вендоренная сборка skinview3d 3.4.2 (включает three.js), лицензия MIT (https://github.com/bs-community/skinview3d).
- `README.md` — этот файл.

## Лицензия

Код сайта (`index.html`, `app.js`) и `skinview3d.bundle.js` (skinview3d, MIT) распространяются по лицензии MIT (файл `LICENSE` в ветке `main`). Скины сообщества загружены с minecraftskins.net и принадлежат их авторам (указаны в карточках); плащи NekoCraft — собственная работа проекта.
