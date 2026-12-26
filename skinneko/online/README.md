# SkinNeko · ветка online

Каталог скинов и плащей для аккаунтов **Microsoft** (online-mode серверы).

- `catalog.json` — индекс каталога (`audience: online`)
- `skins/*.png`, `capes/*.png` — файлы скинов и плащей
- `csl/<ник>.json` — профили CustomSkinLoader (обновляются при публикации из лаунчера NekoCraft)

Публикация из лаунчера NekoCraft с активным Microsoft-аккаунтом создаёт Pull Request в эту ветку. Для офлайн-аккаунтов используйте ветку `offline`.

CustomSkinLoader → `CustomSkinLoader.json`:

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
