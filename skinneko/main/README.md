# SkinNeko — скины и плащи для NekoCraft

SkinNeko — это GitHub-репозиторий-каталог скинов и плащей для лаунчера **NekoCraft** и статическая витрина на GitHub Pages: **https://wyou25f.github.io/SkinNeko/**.

## Ветки

| Ветка | Для кого | Кто публикует |
|---|---|---|
| `online` | Аккаунты **Microsoft** (online-mode серверы) | Только лаунчер с активным Microsoft-аккаунтом |
| `offline` | **Офлайн-аккаунты** (не-Microsoft, offline-mode серверы) | Лаунчер с офлайн-аккаунтом |
| `main` | Витрина GitHub Pages (`index.html`), документация | — |

В каждой ветке `online` / `offline` лежит свой `catalog.json`, папки `skins/`, `capes/` и `csl/`:

```
online/ (или offline/)
├── catalog.json          # каталог скинов и плащей ветки
├── skins/*.png           # скины 64×64 (classic/slim) или HD
├── capes/*.png           # плащи 64×32 (или 22×17)
├── csl/<ник>.json        # профиль CustomSkinLoader для игрока
└── README.md
```

Лаунчер сам выбирает ветку по активному аккаунту: Microsoft → `online`, офлайн → `offline`. В ручных настройках можно указать свой `SkinSourceUrl` (тогда SkinNeko не используется).

## NekoID и витрина

На сайте **https://wyou25f.github.io/SkinNeko/** можно:

- смотреть каталоги веток `online` и `offline` с превью скинов/плащей;
- зарегистрировать **NekoID** (локальный аккаунт витрины в браузере: логин, пароль, режим «Онлайн/Microsoft» или «Офлайн/не-Microsoft», ник Minecraft);
- открыть личный кабинет: хранить собственные PNG в кабинете, скачивать их, получить ссылку на профиль CustomSkinLoader `csl/<ник>.json`.

> NekoID на статической витрине — это локальная учётная запись в вашем браузере (данные не уходят на сервер). Публикация в ветки `online`/`offline` и обновление `csl/<ник>.json` происходят из лаунчера NekoCraft через Pull Request (вход через GitHub Device Flow).

## Как это работает в лаунчере

1. **Настройки → Аккаунты и скины**: поля «Источник скинов» и «SkinNeko Root» можно оставить пустыми/по умолчанию — лаунчер возьмёт `https://raw.githubusercontent.com/wyou25f/SkinNeko`.
2. **Каталог скинов**: загружаются скины и плащи ветки активного аккаунта. При смене аккаунта ветка переключается автоматически.
3. **Опубликовать свой скин/плащ**: войдите через GitHub (по умолчанию используется публичный OAuth-клиент; свой Client ID можно указать в настройках) и нажмите «Опубликовать». Лаунчер создаст ветку, добавит PNG в `skins/` или `capes/`, обновит `catalog.json` и `csl/<ник>.json` (профиль CustomSkinLoader для активного ника) и откроет Pull Request в нужную ветку (`online` или `offline`). После вливания PR каталог и профиль обновляются автоматически.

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
- Профиль игрока: `https://raw.githubusercontent.com/wyou25f/SkinNeko/<ветка>/csl/<ник>.json` — обновляется при публикации скина/плаща из лаунчера под этим ником.
- Формат файла — CustomSkinAPI (`username`, `textures.SKIN.url`, `textures.SKIN.metadata.model`, `textures.CAPE.url`).

## Лицензия

Файлы каталога (catalog.json, index.html) — MIT. Скины и плащи принадлежат их авторам.
