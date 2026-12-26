# NekoCraft Skins — свой источник скинов и плащей

Статический каталог для GitHub Pages. Лаунчер NekoCraft читает `catalog.json` по адресу из настройки **«Источник скинов»** и показывает скины/плащи во вкладке **«Каталог скинов»**. Никакого сервера не нужно: всё хостится на GitHub Pages.

## Структура

```
skins-site/
├── catalog.json        # индекс каталога
├── index.html          # веб-витрина (открывается на Pages)
├── skins/*.png         # скины 64×64 (classic или slim), допускается HD
├── capes/*.png         # плащи 64×32 (или 22×17)
└── README.md
```

### `catalog.json`

```json
{
  "schema": 1,
  "name": "NekoCraft Skins",
  "description": "…",
  "skins": [
    { "id": "neko-classic", "name": "Neko Mint", "author": "NekoCraft",
      "file": "skins/neko-classic.png", "model": "classic",
      "tags": ["кот", "мятный"], "downloads": 0 }
  ],
  "capes": [
    { "id": "mint-cat", "name": "Mint Cat", "author": "NekoCraft",
      "file": "capes/mint-cat.png", "tags": ["кот"], "downloads": 0 }
  ]
}
```

- `id` — уникальный идентификатор (латиница, цифры, дефис).
- `file` — путь относительно `catalog.json`.
- `model` — `classic` или `slim` (у плащей не используется).
- `tags`, `downloads` — необязательные, но лаунчер их показывает.

## Как включить

1. Залейте папку `skins-site` в публичный репозиторий на GitHub (`main`).
2. **Settings → Pages → Build and deployment**: Source = **GitHub Actions**. В репозитории уже лежит workflow `.github/workflows/pages.yml`, который публикует содержимое `skins-site`.
3. Дождитесь деплоя и откройте `https://<логин>.github.io/<репозиторий>/` — должна открыться витрина каталога.
4. В лаунчере: **Настройки → Аккаунты и скины → Источник скинов** = этот URL (без `/catalog.json` на конце).
5. В **Каталог скинов** нажмите «Обновить». Скины и плащи можно применять в один клик.

> Если сайт лежит в отдельном репозитории `username.github.io` (без подпапки) — используйте `https://username.github.io`. Если каталог лежит не в корне Pages, укажите полный путь к папке с `catalog.json`.

## Публикация из лаунчера

В настройках лаунчера укажите **GitHub Client ID** (OAuth App с включённым Device Flow) и **Репозиторий каталога** (`owner/repo` — тот же, где лежит `skins-site` и включены Pages).

Затем в **Каталог скинов → Войти через GitHub → Опубликовать**: лаунчер создаст форк, ветку, загрузит PNG в `skins/` или `capes/`, дополнит `catalog.json` и откроет Pull Request. После ревью и вливания PR каталог обновится автоматически.

## Безопасность

Публикуются только PNG-файлы, которые лаунчер предварительно проверяет (64×64 / 64×32 / HD). Токен GitHub хранится локально в `%APPDATA%\NekoCraft\github.json` и никуда не отправляется, кроме `api.github.com`.
