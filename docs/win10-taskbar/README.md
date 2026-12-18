# Windows 10 taskbar cards

On the horizontal Glimbar taskbar, click the network icon for Control Center, the speaker for output devices, the clock for a calendar, or the bell for notifications. Click the same icon again or press Escape to close. Leave the icon and card for 550 ms to dismiss. The gap between the icon and the card, captured drags and keyboard interaction keep the card open.

## Visual reference

These 100% scale WPF renders use synthetic data. The stock-controls comparison uses the same layout with default WPF widget templates. The original upstream taskbar delegates these actions to Windows.

| Stock controls | Sound |
| --- | --- |
| ![Default WPF slider and scrollbar](StockControls.png) | ![Sound with output selection](Sound.png) |

| Control Center | Calendar | Notifications |
| --- | --- | --- |
| ![Quick controls](ControlCenter.png) | ![Chinese calendar](Calendar.png) | ![Sample notifications](Notifications.png) |

## Data and permissions

- The badge counts retained Windows toasts. With the notification panel disabled, the bell retains the system path. Without existing listener permission, the card reports the access limitation.
- Event lookup uses the selected local day and the existing subscription cache. Availability depends on the calendar provider. Chinese UI shows lunar labels. Week numbers follow ISO 8601.
- The offline table covers 2025–2031. It includes observed dates from the supported national calendars and territories. Regional holidays and recent government changes may be missing. Do not rely on it as a work schedule.
- Device controls depend on driver support. Windows handles new protected networks. Right-click menus and Windows 11 quick settings retain their previous behavior.

## Rebuild the offline resource

From the repository root, use Python 3.11 in a temporary virtual environment. The application build uses the checked-in gzip file directly.

```powershell
python -m pip install holidays==0.111 Babel==2.19.0
python tools/generate_holidays.py
```

The UTF-8 TSV columns are date (yyyyMMdd), region name in Chinese and English, then holiday name for Chinese and English UI. Names fall back to the library's available language. The generator sets gzip time to zero and sorts the rows. See the third-party notices for licenses.

## Manual regression checks

1. Open and switch all four cards. Check click-again, Escape, pointer travel across the gap, scroll-wheel movement and a slider drag outside the card.
2. Open cards at both monitor edges. Repeat with a secondary screen to the left, mixed DPI, auto-hide and reduced motion.
3. Check the initial count against Windows. Receive a toast, open the bell, then dismiss the toast in Windows. The count should decrease and native banners should remain enabled.
4. Check both languages, a month spanning New Year, a lunar leap month, an empty day and denied calendar access.
5. Verify the sound device list, volume and mute. Test Wi-Fi, Bluetooth, brightness and focus only on hardware where state changes are safe. Check fallback links on unsupported devices.
6. Verify Windows 11 and vertical-taskbar routing. Close Glimbar with a card open and check that the window and timers are released.
