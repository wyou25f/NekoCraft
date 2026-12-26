# SkinNeko · ветка offline

Каталог скинов и плащей для **офлайн-аккаунтов** (не-Microsoft, offline-mode серверы).

- `catalog.json` — индекс каталога (`audience: offline`): 60 скинов сообщества (minecraftskins.net, авторы в `author`) и 6 плащей NekoCraft
- `skins/*.png`, `capes/*.png` — файлы скинов 64×64 и плащей 64×32 (реальная UV-раскладка Minecraft)
- `csl/<ник>.json` — профили CustomSkinLoader (обновляются при публикации из лаунчера NekoCraft)

Скины сообщества взяты с [minecraftskins.net](https://www.minecraftskins.net/) и принадлежат их авторам (указаны в карточках и в поле `author`); плащи нарисованы для проекта NekoCraft.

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
