# HiTune Control

Неофіційна програма для Windows, що керує навушниками **UGREEN HiTune H6 Pro**: заміна мобільного застосунку UGREEN Audio на ПК.

*Unofficial Windows tray app for UGREEN HiTune H6 Pro earbuds: ANC, EQ, game mode, touch controls, global hotkeys. Not affiliated with UGREEN.*

<!-- ![HiTune Control](docs/screenshot.png) -->

## Можливості

- Заряд лівого й правого навушника та кейса, оновлюється в реальному часі
- Керування шумом: вимкнено / шумозаглушення / прозорість, рівень (глибоке, середнє, легке, адаптивне)
- Еквалайзер на 8 пресетів
- Ігровий режим, просторовий звук, LDAC, підключення до двох пристроїв
- Датчик носіння, дії на дотики для кожного навушника
- Голосові підказки та їхня гучність
- Пошук навушника звуковим сигналом
- Іконка в треї зі швидким перемиканням режимів
- Глобальні гарячі клавіші з екранними сповіщеннями
- Автозапуск із Windows, автоматичне перепідключення

## Встановлення

Завантаж exe зі сторінки [Releases](../../releases):

| Файл | Що потрібно |
|---|---|
| `HiTuneControl-win-x64.exe` | нічого, працює на будь-якому Windows 10 (2004+) / 11 x64 |
| `HiTuneControl-win-x64-net10.exe` | встановлений [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |

Перед запуском спаруй навушники з Windows.

## Гарячі клавіші за замовчуванням

| Комбінація | Дія |
|---|---|
| Ctrl + Alt + N | наступний режим шуму |
| Ctrl + Alt + G | ігровий режим |
| Ctrl + Alt + E | наступний пресет EQ |
| Ctrl + Alt + H | показати / сховати панель |

Змінити комбінації можна в панелі, у картці «Гарячі клавіші». Налаштування зберігаються в `%APPDATA%\HiTuneControl\settings.json`.

## Збірка з вихідного коду

Потрібен [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
# запуск
dotnet run --project src/HiTuneControl

# один exe + встановлення в %LOCALAPPDATA%\Programs\HiTuneControl і ярлик у меню «Пуск»
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -SelfContained -Install
```

## Структура

```
src/HiTuneControl/   WPF-програма з треєм
tools/HiTuneCtl/     консольна утиліта для налагодження протоколу (сирі команди, лог пакетів)
docs/PROTOCOL.md     опис протоколу
```

## Протокол

Навушники приймають команди через Bluetooth Classic RFCOMM, сервіс `66666666-6666-6666-6666-666666666666`.
Кадри мають вигляд `AA BB CC | cmd | len | data | CRC-16/MODBUS`. Повний опис у [docs/PROTOCOL.md](docs/PROTOCOL.md).

Інші моделі UGREEN з тим самим протоколом (`protocol_type = 1`), найімовірніше, теж працюватимуть, але перевірено лише H6 Pro.
Моделі Magic, S7, H5 Pro, LightBuds використовують інший протокол і не підтримуються.

## Сумісність

Протестовано: HiTune H6 Pro, прошивка 0.2.4, Windows 11.

## Застереження

Проєкт неофіційний і ніяк не пов'язаний з UGREEN. UGREEN і HiTune є торговими марками їхніх власників.
Протокол описано лише для сумісності. Код чи бінарні файли застосунку UGREEN у репозиторії не містяться.
Програму ви використовуєте на власний ризик.

## Ліцензія

[MIT](LICENSE)
