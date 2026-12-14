# מרכז השליטה — איך מעדכנים

תוכנת Windows אחת (`ControlCenter.exe`, C# 5 עם csc של Windows, בלי ספריות) ש**מחליפה** את תוכנות המחשב של ביטיצ'אט, ביטיפוש, VODOS ו-Pulse. המנועים והמסכים שלהן בפנים.

## עדכון של אחת האפליקציות (המקרה הרגיל)

עובדים כרגיל במאגר של האפליקציה ודוחפים ל-`main`. אין צורך לגעת כאן. פעם בשעה גיטהאב בודק את ארבעת המאגרים, ואם קוד המחשב השתנה הוא בונה ומפרסם גרסה, והתוכנות המותקנות מתעדכנות לבד. כדי לא לחכות:

`gh workflow run release.yml -R Xnet2/control-center`

מה נלקח מכל מאגר:

| מאגר | קבצים | איך הוא רץ |
|---|---|---|
| `btchat` | `pc/BTChat.cs` | המחלקה `BTChat.Core` מקומפלת פנימה |
| `btpush` | `pc/Pushim.cs` | המחלקה `Pushim.Core` מקומפלת פנימה |
| `vodos-offline` | `pc/sync.mjs`, `mtp.ps1`, `status.html`, `logo.gif` | Node ארוז, ברקע |
| `pulse` | `bridge/agent.js`, `lib/`, `ps/` | Node ארוז, ברקע |

**דוחפים ל-`main` רק קוד שנבדק**, כי הוא מגיע משם למשתמשים.

חלון חדש או כפתור חדש בתוכנה הנפרדת **לא** מופיע כאן לבד: מוסיפים אותו גם ב-`src/Pages.cs`. קובץ חדש שהמנוע צריך מוסיפים ב-`build.ps1` וב-`release.yml` (הרשימה שבודקת מה השתנה).

### מה אסור לשבור במנועים

- ביטיצ'אט: `Core` עם `Start, Stop, St, Changed, Connected, PeerName, Searching, GOk, GStatus, Accounts, ChromeShown, ShowChrome, HideChrome, AddAccount, RemoveAccount, SetDevice, Reconnect, PairedDevices, LogLines, Log`. המנוע רץ בתוך התוכנה, ולכן חריגה שלא נתפסת בתהליכון שלו מפילה את הכול.
- ביטיפוש: אותו דבר, ועוד `SentToday, QueueCount, SendTest, LastFrom, SourceError`.
- VODOS: `GET /status`, ‏`POST /start?days=N`, ‏`POST /stop` ב-127.0.0.1:47800, ושמות השדות ב-`/status`.
- Pulse: הקובץ `status-*.json` שנשלח לנגן (`device, storages, jobs, auto, autoLeft, autoNote`). הוא מקור הנתונים של המסך.
- תיקיות הנתונים של כל תוכנה נשארות כמו שהן.

## שינוי בתוכנה עצמה

1. משנים ב-`src/`, בונים ומצלמים.
2. כותבים ב-`NOTES.md` מה חדש (בעברית, קצר). `VERSION` הוא שני מספרים (`2.0`); המספר השלישי עולה לבד.
3. דחיפה ל-`main` של שינוי ב-`src/`, באייקונים או ב-`build.ps1` מפרסמת גרסה.

| קובץ | מה בו |
|---|---|
| `src/App.cs` | הפעלה, התקנה, עדכון עצמי |
| `src/Ui.cs` | החלון הראשי, התפריט ליד השעון, השאלה בהדלקה |
| `src/Pages.cs` | המסך של כל שירות |
| `src/Engines.cs` | הפעלה ועצירה של המנועים, פריסת הקבצים הארוזים |
| `src/Core.cs` | הגדרות, זיהוי ועצירה של התוכנות הנפרדות הישנות (`services.json`) |
| `src/host/host.cjs` | נטען לפני `sync.mjs` ו-`agent.js` ומחבר אותם לתוכנה בלי לשנות אותם |

## בדיקות

- בנייה: `.\build.ps1 -Apps <תיקייה עם ארבעת המאגרים> -Node <node.exe בגרסה של NODE_VERSION>`
- צילום בלי להתקין (מ-PowerShell, לא מ-Git Bash): `Start-Process .\ControlCenter.exe -ArgumentList '/shot','C:\path\out.png','vodos' -Wait` (גם `main`, `ask`, `more`, `btchat`, `btpush`, `pulse`).
- מנוע אחד לחצי דקה בלי להתקין: `-ArgumentList '/try','pulse','C:\path\out.txt'`. עוצר קודם את התוכנה הנפרדת של אותו שירות.
- הפעלה רגילה **מתקינה** ב-`%LOCALAPPDATA%\ControlCenter`. לא מריצים סתם לבדיקה.
- מתוך Claude, `%LOCALAPPDATA%` והרישום הם עותק פרטי. התקנה אמיתית רק דרך הטרמינל של המשתמש.
- יומן: `%LOCALAPPDATA%\ControlCenter\log.txt`.
