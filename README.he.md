<div align="center">

<img src="docs/media/icon.png" width="112" alt="האייקון של Kitte">

# Kitte

**מבקשים בקול או בכתב, ו-Kitte עושה את זה על המחשב.**

גרסה 1.0.7 · ‏macOS 26 ומעלה, Apple Silicon · ‏Windows 10 או 11 · קוד פתוח (GPL-3.0)

[האתר](https://kitte.app/he/) · עברית · [English](README.md)

</div>

<div dir="rtl">

העוזר הזה חי בנוטש שבראש המסך של המק, או בשורת המשימות ב־Windows. הוא רואה מה פתוח, לוחץ ומקליד עם סמן משלו, ובודק שזה הצליח. לפני שליחה, תשלום או מחיקה הוא מבקש אישור, אלא אם כיבית את זה בהגדרות.

## איך זה נראה

הסרטון, [**במק**](site/media/he/kite-film.mp4) או [**ב־Windows**](site/media/he/win/kite-film.mp4) (בלי קול). התמונות כאן הן מהמק, וב[אתר](https://kitte.app/he/) רואים את שניהם.

### מדברים ומקבלים תשובה

<img src="docs/media/talk.gif" width="720" alt="לחיצה על העפיפון, שאלה בקול ותשובה על המסך">

### הוא עובד מול העיניים

<img src="docs/media/work.gif" width="720" alt="Kitte עובר על ארבעה מיילים והופך אותם למשימות">

### מסמנים טקסט ואומרים מה לעשות

<img src="docs/media/text.gif" width="720" alt="טקסט מסומן, הבקשה ״תקצר״, והטקסט הקצר נכנס במקומו">

### הוא אומר כשמשהו קורה

<img src="docs/media/tell.gif" width="720" alt="״תגיד לי כשההורדה נגמרת״: העבודה נמשכת, וכשההורדה מסתיימת מופיעה הודעה">

### מראים לו פעם אחת

<img src="docs/media/teach.gif" width="720" alt="״תראה איך אני מכין דוח״: Kitte מסתכל, ובפעם הבאה מכין את הדוח בעצמו">

### הוא עובד תוך כדי שמדברים

<img src="docs/media/follow.gif" width="720" alt="״תצייר את מה שאני מסביר״: מישהו מסביר איך נוצר גשם, ו־Kitte מצייר תוך כדי הדיבור">

### ההחלטה נשארת אצל המשתמש

<img src="docs/media/approve.gif" width="720" alt="Kitte כותב הודעה ומחכה לאישור לפני השליחה">

<sub>הסרטונים הם הדמיה: הם מצוירים מהרכיבים של האפליקציה, עם תוכן מומצא ובקצב מהיר מהמציאות.</sub>

### הוא מצייר בזמן אמת

<img src="docs/media/draw.gif" width="320" alt="Kitte מצייר חתול, קו אחר קו">

<sub>״תצייר לי חתול״: ציור אמיתי שהמוח Claude עשה, כמו שהוא הופיע על המסך. מוצג במהירות כפולה.</sub>

הוא מצייר עם העכבר גם באפליקציה שפתוחה, ויכול להעתיק את קווי המתאר של לוגו מתמונה.

## מסכים מהאפליקציה

| פתיחה ראשונה | בחירת מוח | הרשאות |
|:---:|:---:|:---:|
| <img src="docs/media/screen-talk.png" width="240" alt="מסך הפתיחה"> | <img src="docs/media/screen-brain.png" width="240" alt="בחירה בין Claude ל-Codex"> | <img src="docs/media/screen-permissions.png" width="240" alt="מסך ההרשאות"> |

| הגדרות | תשובה ככרטיס | טבלה בכרטיס |
|:---:|:---:|:---:|
| <picture><source media="(prefers-color-scheme: dark)" srcset="docs/media/screen-settings-dark.png"><img src="docs/media/screen-settings.png" width="240" alt="דף ההגדרות"></picture> | <img src="docs/media/card-list.png" width="240" alt="כרטיס סיכום"> | <img src="docs/media/card-table.png" width="240" alt="כרטיס עם טבלה"> |

<details>
<summary><b>כל הפתיחה הראשונה, ברצף</b></summary>
<br>
<img src="docs/media/onboarding.gif" width="420" alt="מסכי הפתיחה הראשונה ברצף">
</details>

| הדרכה כשנותנים הרשאה | הודעה כשיש עדכון |
|:---:|:---:|
| <img src="docs/media/permission.gif" width="360" alt="גרירת Kitte לתוך רשימת ההרשאות"> | <img src="docs/media/screen-update.png" width="270" alt="הודעה על גרסה חדשה עם עדכון עכשיו ומחר"> |

## איך זה בנוי

המוח חושב, והאפליקציה מבצעת. המוח לא נוגע במחשב ישירות: הוא מציע צעד, והליבה בודקת אם מותר לבצע אותו.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/architecture-dark.png">
  <img src="docs/media/architecture.png" width="720" alt="תרשים: המשתמש, Kitte על המק (ממשק, ליבה, ידיים, עיניים ואוזניים), והמוח">
</picture>

### הלולאה

<img src="docs/media/loop.gif" width="720" alt="רואה, מחליט, פועל, בודק, וחוזר חלילה">

כל משימה היא חזרה על אותם ארבעה צעדים, עד שהיא נגמרת או שעוצרים אותה.

| חלק | מה הוא עושה | איפה בקוד |
|---|---|---|
| לולאה | מנהלת משימה מתחילתה ועד סופה | [`AgentLoop.swift`](Sources/KitteKit/AgentLoop.swift) |
| בטיחות | מחליטה מה דורש אישור ומה חסום | [`SafetyPolicy.swift`](Sources/KitteKit/SafetyPolicy.swift) |
| זיכרון | שומר העדפות ודרכים שעבדו | [`Memory.swift`](Sources/KitteKit/Memory.swift) |
| מוח | מדבר עם Claude Code או Codex, עם מפתח משלך או עם מנוי ChatGPT שלך | [`ClaudeCodeSession.swift`](Sources/KitteKit/ClaudeCodeSession.swift), [`CodexServer.swift`](Sources/KitteKit/CodexServer.swift) |
| למי דיברו | מבדיל בין פנייה ל-Kitte לשיחה בחדר | [`Addressee.swift`](Sources/KitteKit/Addressee.swift) |
| עיניים | צילום המסך | [`ScreenCapturer.swift`](Sources/Kitte/System/ScreenCapturer.swift) |
| ידיים | עכבר ומקלדת | [`InputController.swift`](Sources/Kitte/System/InputController.swift) |
| ממשק | הנוטש, הכרטיסים והסמן | [`UI`](Sources/Kitte/UI) |

זה הקוד של המק. בגרסה ל־Windows יש אותם חלקים, ב־C#:‏ [Windows](Windows/README.he.md).

הליבה (`KitteKit`) לא תלויה במסך או במקלדת, ולכן אפשר לבדוק אותה לבד, עם בדיקות אוטומטיות.

## פרטיות ובטיחות

- **מה יוצא מהמחשב:** בזמן משימה נשלחים למוח שבחרת (Claude או Codex) הבקשה, הטקסט שסימנת, צילומי מסך, ומה ש-Kitte זוכר ונוגע למשימה. כך גם תמונות של חלון שביקשת לעקוב אחריו, ומה שעושים בזמן שמראים ל-Kitte משהו. כשההקשבה פועלת נשלחים גם משפטים שנשמעו, כדי להבין אם פנו ל-Kitte. כשצריך מידע מהרשת, המוח מחפש אותו בעצמו. במק, macOS הופך את הדיבור לטקסט, וייתכן שההקלטה תעובד אצל Apple. ב־Windows הקול נשאר במחשב. הרשימה המלאה: [פרטיות](https://kitte.app/he/privacy.html).
- **מה נשמר בו:** ההיסטוריה, הזיכרון, ההגדרות ורישום הפעילות. מי שעושה את Kitte לא מקבל מזה כלום.
- **עצירה מיידית:** Esc פעמיים, כפתור העצירה, או לומר ״עצור״.
- **לא להסתכל:** אומרים ״תפסיק להסתכל״, והוא לא רואה כלום על המסך עד שאומרים ״אפשר להסתכל״ או מכבים ומדליקים את ההקשבה.
- **סיסמאות:** Kitte לא אמור להקליד אותן. מקלידים אותן לבד.
- הוא יכול לטעות. קוראים לפני שמאשרים.

## התקנה

| המחשב שלך | הורדה |
|---|---|
| ‏Mac: ‏macOS 26 ומעלה, Apple silicon | [Kitte.dmg](https://github.com/rotem221/kite-notch/releases/latest/download/Kitte.dmg) |
| ‏Windows 10 או 11: ‏Intel,‏ AMD או Arm | [Kitte-Setup.exe](https://github.com/rotem221/kite-notch/releases/latest/download/Kitte-Setup.exe) |

זו אותה גרסה לשניהם, מאותו [דף גרסה](https://github.com/rotem221/kite-notch/releases/latest).

**במק:** פותחים את הקובץ, גוררים את Kitte לתיקיית היישומים ופותחים. בפעם הראשונה macOS שואל אם לפתוח אפליקציה מהאינטרנט. בוחרים "פתח".

**עדכונים:** כשיוצאת גרסה חדשה קופצת הודעה קטנה עם ״עדכון עכשיו״ ו״מחר״. רואים בה את ההורדה, ובסוף מגיעה הודעה שהעדכון הסתיים. אפשר גם לבדוק בהגדרות. לא צריך חשבון. זה עובד אותו דבר במק וב־Windows, וכל אחד מקבל את הקובץ של המערכת שלו.

**במק, מהקוד** (צריך Xcode 27.3 ומעלה, עם ה-SDK של macOS 27.3):

</div>

```bash
git clone https://github.com/rotem221/kite-notch.git
cd kite-notch
./build.sh --open
```

<div dir="rtl">

בפתיחה הראשונה, בשתי המערכות, בוחרים מוח, Claude או Codex, ומאשרים הרשאות. Kitte עובד דרך התוכנה של המוח, Claude Code או Codex. אם היא לא במחשב, כפתור באותו מסך מתקין אותה מהאתר של מי שעשה אותה. Claude עובד עם מפתח API משלך מ-[Anthropic](https://platform.claude.com/settings/keys). Codex עובד עם מנוי ChatGPT שלך, שמאשרים בדף של OpenAI, או עם מפתח מ-[OpenAI](https://platform.openai.com/api-keys). עם מפתח משלמים ישירות להם לפי שימוש, ולכן כדאי לקבוע אצלם מגבלת הוצאה. Kitte עצמו לא עולה כלום. המפתח או ההתחברות נשמרים ב-Keychain של המק, או ב״מנהל האישורים״ של Windows. Kitte מדבר עברית ואנגלית: השפה נקבעת לפי המחשב, ואפשר להחליף אותה במסך הראשון ובהגדרות.

**ב־Windows:** פותחים את `Kitte-Setup.exe`. ההתקנה היא רק למשתמש שלך, או לכל מי שמשתמש במחשב, אם בוחרים בזה. בפתיחה הראשונה בוחרים גם איפה Kitte נמצא: בשורת המשימות ליד השעון, צף מעליה, בראש המסך, או רק כשצריך. הקובץ עדיין לא חתום, ולכן Windows עשוי להציג ״Windows הגן על המחשב שלך״. אם הורדת אותו מהקישור למעלה, לוחצים ״מידע נוסף״ ואז ״הפעל בכל זאת״. אם Kitte כבר מותקן, ההתקנה מזהה אותו, מחליפה את הקבצים ומשאירה את ההגדרות. זו הגרסה הראשונה ל־Windows, והיא חדשה על מחשבים אמיתיים. הקוד שלה, ואיך בונים אותה: [Windows](Windows/README.he.md).

## עוד לקרוא

- [המדריך המלא](docs/DETAILS.md): שימוש, בטיחות, בדיקות ומגבלות
- [הארכיטקטורה לעומק](docs/ARCHITECTURE.md) (באנגלית)
- [קרדיטים](docs/CREDITS.md) (באנגלית)

## רישיון

© 2026 יוצרי Kitte. ‏Kitte היא תוכנה חופשית ברישיון [GPL-3.0](LICENSE): מותר להשתמש, לשנות ולהפיץ, ומי שמפיץ גרסה משלו משאיר גם את הקוד שלה פתוח. Kitte ניתן כמו שהוא, בלי אחריות. רוצים לעזור? [CONTRIBUTING.md](CONTRIBUTING.md).

Kitte הוא פרויקט עצמאי. הוא לא נוצר, אושר או מומן על ידי Anthropic,‏ OpenAI,‏ Apple או Microsoft. ראו גם [תנאי שימוש](https://kitte.app/he/terms.html) ו[פרטיות](https://kitte.app/he/privacy.html).

</div>
