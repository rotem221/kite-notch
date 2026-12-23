"""The words of the two other pages: privacy and accessibility."""

updated = dict(en="Last updated: December 23, 2026", he="עודכן לאחרונה: 23 בדצמבר 2026")

docs = dict(en=dict(
privacy=dict(title="Privacy", lead="Kite has no server and no accounts, and the people who make it receive nothing about you.", body="""
<h2>This web site</h2>
<ul>
<li>No cookies, no visitor counting, no ads, and no fonts or code from other companies.</li>
<li>If you change the accessibility settings, your choice is saved in your own browser. It is not sent anywhere, and “Reset everything” clears it.</li>
<li>The site is hosted by Vercel, which sees your network address and browser type when it sends you the page, as with any site. The links to GitHub lead to GitHub, under its own privacy policy.</li>
</ul>
<h2>What the app sends, and to whom</h2>
<ul>
<li><b>To the brain you chose (Claude or Codex):</b> during a task, your request, pictures of the screen, the text and buttons on it, and what Kite remembers that matters for the task. Anything visible on the screen can be in the picture. It goes with your own API key, under the terms and privacy policy of Anthropic or OpenAI.</li>
<li><b>While Kite listens:</b> the text of sentences it hears goes to that brain too, to tell whether they were meant for Kite. That can include other people in the room. Kite listens only after you turn it on.</li>
<li><b>To Apple:</b> macOS turns speech into text. When Kite listens all the time and your Mac can do it for your language, this happens on the Mac. Otherwise the recording may be processed by Apple.</li>
<li><b>To search and web sites:</b> when something has to be looked up, the brain searches for it. If it cannot, Kite sends the search words to DuckDuckGo and opens a few of the results.</li>
<li><b>To GitHub:</b> a released copy of Kite asks GitHub a few times a day whether there is a new version. A copy you built yourself does not.</li>
<li><b>The camera:</b> only when you ask to show Kite something, for a few seconds. The picture goes to the brain.</li>
</ul>
<h2>What stays on your Mac</h2>
<ul>
<li>Your last 200 tasks, what Kite remembers, your settings and a technical log are kept in <code dir="ltr">~/Library/Application Support/Kite</code>. The history is text only. The log normally leaves out the words that were spoken.</li>
<li>Claude Code and Codex keep files of their own about each conversation. Those of Claude Code can include pictures of the screen, and Kite removes the ones it created after about a day.</li>
<li>Your API key is kept in your Mac’s Keychain, and goes only to the company that gave it to you. Remove it in Settings › Advanced › Brain.</li>
<li>Kite does not store passwords, and does not act in password managers.</li>
</ul>
<h2>Your choices</h2>
<ul>
<li>Stop listening with one click on the kite. Take back a permission in System Settings › Privacy &amp; Security.</li>
<li>Tell Kite to forget something it remembers. To delete everything, remove the key in Settings, quit Kite and delete the folder above.</li>
<li>Close or hide what you do not want sent before you start a task.</li>
<li>What was already sent to Anthropic or OpenAI is managed in your account there.</li>
</ul>
<h2>Children</h2>
<p>Kite is not meant for children, and does not knowingly collect information about anyone.</p>
<h2>Questions and changes</h2>
<p>When Kite changes what it sends or keeps, this page changes with it, and its full history is public in the code. For a question, <a href="{repo}/issues">open an issue on GitHub</a>. Issues are public, so leave personal details out.</p>
"""),
accessibility=dict(title="Accessibility", lead="This site should work for everyone: with a keyboard, with a screen reader, with large text, and without motion.", body="""
<h2>The standard</h2>
<p>The site was built toward WCAG 2.1 at level AA, which also covers the Israeli standard SI 5568. This is our own check, not a certificate from an outside expert.</p>
<h2>What is built in</h2>
<ul>
<li>Everything works with the keyboard, with a clear mark on the item in focus and a link that skips to the content. The Esc key closes every window.</li>
<li>Headings, buttons, pictures and films have names for screen readers. Decoration is hidden from them.</li>
<li>When “Reduce motion” is on in your Mac or phone, the page is still. The films can always be paused, and have no sound.</li>
<li>The page fits a phone and enlarged text without scrolling sideways.</li>
</ul>
<h2>The accessibility settings</h2>
<p>The round button at the bottom left of every page opens them: text size, high contrast, shades of gray, highlighted links, a readable font, text spacing, no motion, a large pointer and a reading guide. Your choice is kept in your browser for the next visit.</p>
<h2>What we checked</h2>
<p>On December 23, 2026 we checked every page in both languages in Chrome, at the width of a computer and of a phone: names of controls, headings, color contrast, size of touch targets, keyboard use, enlarged text and reduced motion.</p>
<h2>Known limits</h2>
<ul>
<li>The site has not been fully tested with a screen reader, or by people with disabilities.</li>
<li>The films show Kite on a screen and have no spoken description. A text description is attached to each part.</li>
<li>Dragging the kite and the cards is only for fun. Nothing on the page depends on it.</li>
<li>GitHub, where the code and the download are, is not ours to fix.</li>
</ul>
<h2>Something does not work?</h2>
<p><a href="{repo}/issues">Tell us on GitHub</a>: which page, what you tried to do, and which browser or assistive tool you use. Kite is a volunteer project, and accessibility problems come first.</p>
""")),
he=dict(
privacy=dict(title="פרטיות", lead="ל־Kite אין שרת ואין חשבונות, ומי שבונה אותו לא מקבל שום מידע עליך.", body="""
<h2>האתר הזה</h2>
<ul>
<li>אין עוגיות, אין ספירת מבקרים, אין פרסומות, ואין גופנים או קוד של חברות אחרות.</li>
<li>שינוי בהגדרות הנגישות נשמר בדפדפן שלך בלבד. הוא לא נשלח לשום מקום, ו״איפוס הכול״ מוחק אותו.</li>
<li>האתר מאוחסן ב־Vercel, שרואה את כתובת הרשת ואת סוג הדפדפן שלך כשהוא שולח את הדף, כמו בכל אתר. הקישורים ל־GitHub מובילים אליו, לפי מדיניות הפרטיות שלו.</li>
</ul>
<h2>מה האפליקציה שולחת, ולמי</h2>
<ul>
<li><b>למוח שבחרת (Claude או Codex):</b> בזמן משימה נשלחים הבקשה, תמונות של המסך, הטקסט והכפתורים שעליו, ומה ש־Kite זוכר ונוגע למשימה. כל מה שרואים על המסך יכול להיכלל בתמונה. זה עובר עם מפתח ה־API שלך, לפי התנאים ומדיניות הפרטיות של Anthropic או OpenAI.</li>
<li><b>כש־Kite מקשיב:</b> גם הטקסט של משפטים שהוא שומע נשלח למוח, כדי להבין אם פנו אליו. אלה יכולים להיות גם דברים שאנשים אחרים בחדר אומרים. Kite מקשיב רק אחרי שמדליקים אותו.</li>
<li><b>ל־Apple:</b> ‏macOS הופך דיבור לטקסט. בהקשבה רצופה, אם המק יודע לעשות את זה בשפה שלך, זה קורה במק עצמו. אחרת ייתכן שההקלטה תעובד אצל Apple.</li>
<li><b>לחיפוש ולאתרים:</b> כשצריך לברר משהו, המוח מחפש. אם הוא לא מצליח, Kite שולח את מילות החיפוש ל־DuckDuckGo ופותח כמה מהתוצאות.</li>
<li><b>ל־GitHub:</b> גרסה שהורדה שואלת את GitHub כמה פעמים ביום אם יש גרסה חדשה. גרסה שנבנתה מהקוד לא שואלת.</li>
<li><b>המצלמה:</b> רק כשמבקשים להראות ל־Kite משהו, לכמה שניות. התמונה נשלחת למוח.</li>
</ul>
<h2>מה נשאר במק</h2>
<ul>
<li>‏200 המשימות האחרונות, מה ש־Kite זוכר, ההגדרות ויומן טכני נשמרים בתיקייה <code dir="ltr">~/Library/Application Support/Kite</code>. ההיסטוריה היא טקסט בלבד. ביומן לא נרשמות, בדרך כלל, המילים שנאמרו.</li>
<li>‏Claude Code ו־Codex שומרים קבצים משלהם על כל שיחה. אצל Claude Code הם יכולים לכלול תמונות מסך, ו־Kite מוחק את אלה שהוא יצר אחרי יום בערך.</li>
<li>מפתח ה־API שלך נשמר ב־Keychain של המק, ונשלח רק לחברה שנתנה אותו. מסירים אותו בהגדרות › מתקדם › מוח.</li>
<li>‏Kite לא שומר סיסמאות, ולא פועל בתוך מנהלי סיסמאות.</li>
</ul>
<h2>מה בשליטתך</h2>
<ul>
<li>לחיצה אחת על העפיפון מפסיקה את ההקשבה. הרשאות מבטלים בהגדרות המערכת › פרטיות ואבטחה.</li>
<li>אפשר לבקש מ־Kite לשכוח משהו. כדי למחוק הכול, מסירים את המפתח בהגדרות, סוגרים את Kite ומוחקים את התיקייה שלמעלה.</li>
<li>לפני משימה, כדאי לסגור או להסתיר מה שלא רוצים שיישלח.</li>
<li>מה שכבר נשלח ל־Anthropic או ל־OpenAI מנוהל בחשבון שלך אצלן.</li>
</ul>
<h2>ילדים</h2>
<p>‏Kite לא מיועד לילדים, ולא אוסף ביודעין מידע על אף אחד.</p>
<h2>שאלות ושינויים</h2>
<p>כשמשתנה מה ש־Kite שולח או שומר, גם הדף הזה משתנה, וכל ההיסטוריה שלו גלויה בקוד. לשאלה, <a href="{repo}/issues">אפשר לפתוח פנייה ב־GitHub</a>. הפניות גלויות לכולם, אז עדיף בלי פרטים אישיים.</p>
"""),
accessibility=dict(title="הצהרת נגישות", lead="האתר הזה צריך לעבוד לכולם: עם מקלדת, עם קורא מסך, עם טקסט גדול ובלי תנועה.", body="""
<h2>התקן</h2>
<p>האתר נבנה לפי הנחיות WCAG 2.1 ברמה AA, שכוללות גם את דרישות התקן הישראלי ת״י 5568. זו בדיקה שלנו, ולא אישור של מומחה חיצוני.</p>
<h2>מה מובנה באתר</h2>
<ul>
<li>הכול עובד במקלדת, עם סימון ברור של הרכיב הפעיל וקישור שמדלג לתוכן. המקש Esc סוגר כל חלון.</li>
<li>לכותרות, לכפתורים, לתמונות ולסרטונים יש שמות לקוראי מסך. קישוטים מוסתרים מהם.</li>
<li>כש״הפחתת תנועה״ פועלת במק או בטלפון, הדף עומד במקום. את הסרטונים תמיד אפשר להשהות, ואין בהם קול.</li>
<li>הדף מתאים לטלפון ולטקסט מוגדל בלי גלילה הצידה.</li>
</ul>
<h2>הגדרות הנגישות</h2>
<p>הכפתור העגול משמאל למטה, בכל דף, פותח אותן: גודל טקסט, ניגודיות גבוהה, גווני אפור, הדגשת קישורים, גופן קריא, ריווח טקסט, עצירת תנועה, סמן גדול וסרגל קריאה. הבחירה נשמרת בדפדפן לביקור הבא.</p>
<h2>מה בדקנו</h2>
<p>ב־23 בדצמבר 2026 בדקנו את כל הדפים בשתי השפות ב־Chrome, ברוחב של מחשב ושל טלפון: שמות של כפתורים, כותרות, ניגודיות צבעים, גודל אזורי מגע, שימוש במקלדת, טקסט מוגדל והפחתת תנועה.</p>
<h2>מגבלות ידועות</h2>
<ul>
<li>האתר לא נבדק באופן מלא עם קורא מסך, וגם לא בידי אנשים עם מוגבלות.</li>
<li>הסרטונים מראים את Kite על המסך ואין בהם תיאור בקול. לכל חלק מצורף תיאור בטקסט.</li>
<li>גרירת העפיפון והכרטיסים היא רק להנאה. שום דבר בדף לא תלוי בה.</li>
<li>‏GitHub, ששם נמצאים הקוד וההורדה, לא בשליטתנו.</li>
</ul>
<h2>משהו לא עובד?</h2>
<p><a href="{repo}/issues">אפשר לספר לנו ב־GitHub</a>: באיזה דף, מה ניסית לעשות, ובאיזה דפדפן או כלי עזר. ‏Kite הוא פרויקט בהתנדבות, ובעיות נגישות מטופלות ראשונות.</p>
""")))
