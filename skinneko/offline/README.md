# SkinNeko · ветка offline

Каталог скинов и плащей для **офлайн-аккаунтов** (не-Microsoft, offline-mode серверы).

- `catalog.json` — индекс каталога (`audience: offline`)
- `skins/*.png`, `capes/*.png` — файлы скинов и плащей
- `csl/<ник>.json` — профили CustomSkinLoader (обновляются при публикации из лаунчера NekoCraft)

Публикация из лаунчера NekoCraft с активным офлайн-аккаунтом создаёт Pull Request в эту ветку. Для Microsoft-аккаунтов используйте ветку `online`.

CustomSkinLoader → `CustomSkinLoader.json`:

```json
{
  "loadlist": [
    {
      "name": "SkinNeko",
      "type": "CustomSkinAPI",
      "root": "https://raw.githubusercontent.com/wyou25f/SkinNeko/offline/csl/"
    }
  ]
}
```
