# claude-code-project

**Суфлер 1.8 Lite** для Windows: слухає розмову в Meet або Zoom, показує її текстом і підказує відповіді на запитання. Версія для слабких комп'ютерів без AVX і без придатної відеокарти.

Розмову розпізнає Vosk на процесорі. Groq точніше розпізнає запитання й генерує відповідь.

| Папка | Що в ній |
| --- | --- |
| `Source` | Код (C# / WPF), тести й сценарій збірки. Технічний опис у `Source/README.md` |
| `Licenses` | Ліцензії сторонніх компонентів |
| `tools` | Збірка в Linux та імітація сервера для тестів |
| `Інструкція.txt` | Інструкція для користувача |

## Збірка

Готових програм, бібліотек і моделей у репозиторії немає. Перед збіркою:

1. Покладіть у корінь `NAudio.Core.dll` і `NAudio.Wasapi.dll` з папки `lib/netstandard2.0` пакетів [NAudio.Core 2.2.1](https://www.nuget.org/packages/NAudio.Core/2.2.1) і [NAudio.Wasapi 2.2.1](https://www.nuget.org/packages/NAudio.Wasapi/2.2.1).
2. Створіть папку `Light` і покладіть у неї чотири DLL з архіву `vosk-win64-0.3.45.zip` ([Vosk 0.3.45](https://github.com/alphacep/vosk-api/releases/tag/v0.3.45)).
3. У Windows з .NET Framework 4.8 виконайте `.\Source\build.ps1`. У Linux: `tools/build.sh Source .` (змінні описані у файлі).

Мовні моделі програма завантажує сама під час першого запуску. Ключ Groq кожен вводить свій; у коді ключів немає.

## Тести

Збірка з параметром `-Test` (або `test` у Linux) створює `Check.exe`. Режими `offline`, `noise`, `words`, `theme`, `ui` працюють одразу. Для `light` і `cloud` потрібні власні записи мовлення `work/test/uk.wav`, `ru.wav`, `en.wav` (моно PCM 16 кГц, 16 біт), для `light` ще й моделі в `Models`. Режими `cloud` та `install` звертаються до `tools/mock.py`: `Check.exe cloud http://127.0.0.1:8099/`.

## Стан перевірки

Автотести пройдено у Wine. Ще не перевірено: справжня Windows, справжній ключ Groq, захоплення системного звуку та швидкість на AMD A4-3400.
