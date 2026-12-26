"""The words of the other pages: terms of use, privacy and accessibility."""

updated = dict(en="Last updated: December 26, 2026", he="עודכן לאחרונה: 26 בדצמבר 2026")

docs = dict(en=dict(
terms=dict(title="Terms of use", lead="Kitte is free, it runs on your computer, and it works with your own API key or your ChatGPT plan. This is what that means for you.", body="""
<h2>Your rights to the software</h2>
<p>Kitte is free software under the <a href="{repo}/blob/main/LICENSE">GPL-3.0</a>. You may use it, study it, change it and share it. If you share a version of your own, share its code under the same license. This page explains how Kitte is meant to be used. It takes nothing away from the rights the license gives you.</p>
<h2>Your key or your plan</h2>
<ul>
<li>With Claude, Kitte works only with your own API key from Anthropic. It does not ask for your Claude sign-in, and does not use it.</li>
<li>With Codex, you choose: your own API key from OpenAI, or your ChatGPT plan. You sign in to the plan on OpenAI’s own page, through the way OpenAI made for open source apps. Kitte never sees your password.</li>
<li>Your agreement for the brain is with the company that gave you the key or the plan. With a key, you pay that company for what you use, so set a spending limit on its site. With a plan, what Kitte does counts towards the plan’s limits, together with your other use of it. Kitte adds no fee and gets no share. Prices and limits are theirs.</li>
<li>Kitte is an independent project, and these companies do not stand behind it. They can change, limit or block the connection, and may also limit or close an account that breaks their rules. Whether and how you connect an account is your choice and your responsibility.</li>
<li>Their rules apply to what you do with Kitte. Anthropic, with a key: <a href="https://www.anthropic.com/legal/commercial-terms">Commercial Terms</a> and <a href="https://www.anthropic.com/legal/aup">Usage Policy</a>. OpenAI, with a key: <a href="https://openai.com/policies/services-agreement/">Services Agreement</a>; with a ChatGPT plan: <a href="https://openai.com/policies/terms-of-use/">Terms of Use</a>, or your organization’s agreement; and always the <a href="https://openai.com/policies/usage-policies/">Usage Policies</a>.</li>
<li>Use a key or an account that belongs to you or that you were allowed to use, and do not pass it on.</li>
<li>Kitte runs the Claude Code or Codex program that is installed on your computer, as its maker published it. Each has terms of its own.</li>
</ul>
<h2>You are in charge</h2>
<ul>
<li>Kitte clicks and types on your computer, in your name. What you ask for and what you approve is your responsibility, also when it is sent, bought or deleted.</li>
<li>The brain is an AI, and it can be wrong. Check facts, amounts, names and addresses before you rely on them, and keep a backup of what matters.</li>
<li>Do not let Kitte decide alone in medical, legal, financial, insurance, work, housing or school matters. A qualified person should check, and people it affects should know that AI was used.</li>
<li>Do not use it in an emergency, or where a mistake can hurt someone.</li>
<li>When Kitte writes to other people for you, do not present it as a person to someone who asks.</li>
</ul>
<h2>Other people</h2>
<ul>
<li>Your screen and the room can hold information about others. Use Kitte with it only if you are allowed to, and tell the people around you when it listens.</li>
<li>On a computer of your work or school, ask first if a tool like this is allowed there.</li>
<li>The companies behind the brains forbid, among other things, spying on people, breaking into systems, fraud and spam. They can close an account that is used that way.</li>
</ul>
<h2>Age</h2>
<p>Kitte is made for people aged 18 and over. Anthropic and OpenAI have age rules of their own for their services.</p>
<h2>No warranty</h2>
<p>Kitte comes as it is, at no cost and without a warranty of any kind. As far as the law allows, the people who make it are not liable for damage or loss from using it, including lost files, messages that were sent and charges for the brain. Sections 15 and 16 of the license say this in full. Rights that the law does not let anyone give up stay yours.</p>
<h2>Names</h2>
<p>Kitte is an independent project. It is not made, approved or sponsored by Anthropic, OpenAI, Apple or Microsoft. Claude and Claude Code are trademarks of Anthropic. OpenAI, ChatGPT and Codex are trademarks of OpenAI. Apple, Mac and macOS are trademarks of Apple. Microsoft, Windows and Outlook are trademarks of Microsoft. They appear here only to say what Kitte works with.</p>
<h2>Changes and questions</h2>
<p>If this page changes, the date above changes, and every earlier version stays in the project’s history. Questions: <a href="{repo}/issues">open an issue on GitHub</a>. Issues are public, so leave out private details.</p>
"""),
privacy=dict(title="Privacy", lead="Kitte has no server and no accounts, and the app tells the people who make it nothing about you.", body="""
<h2>This web site</h2>
<ul>
<li>No cookies, no ads, and no fonts from other companies.</li>
<li>Visits are counted by Vercel, the company that hosts the site: which page, which site you came from, the country and city, and the type of device, system and browser. It uses no cookie. What tells one visitor from another is replaced every day, so nobody is followed from day to day or to other sites. We see totals only, not who you are.</li>
<li>If you change the accessibility settings, choose between Mac and Windows, or change the language, your choice is saved in your own browser. The first time, the page picks Hebrew or English by your browser’s languages and your computer’s time zone. None of this is sent anywhere. “Reset everything” clears the accessibility settings.</li>
<li>The site is hosted by Vercel, which sees your network address and browser type when it sends you the page, as with any site. The links to GitHub lead to GitHub, under its own privacy policy.</li>
</ul>
<h2>What the app sends, and to whom</h2>
<ul>
<li><b>To the brain you chose (Claude or Codex):</b> during a task, your request, pictures of the screen, the text and buttons on it, and what Kitte remembers that matters for the task. Anything visible on the screen can be in the picture. It goes with your own API key or ChatGPT plan, under the terms and privacy policy of Anthropic or OpenAI.</li>
<li><b>Text you selected:</b> when you ask for something while text is selected, that text goes with the request.</li>
<li><b>“Tell me when…”:</b> Kitte looks at the window you asked about every couple of seconds, also while another window covers it, and compares the pictures on your computer. A picture that changed goes to the brain. This ends when it happens, when you say “stop watching”, or after the time you gave (two hours if you gave none, and 10 hours at most).</li>
<li><b>“Watch how I do it”:</b> from that moment until you say you are done, Kitte notes the apps and controls you click and what you type, with small pictures where a control has no name, and sends them to the brain to learn the steps. It leaves out password fields, long numbers and the apps it never looks at. Do not show it anything secret.</li>
<li><b>What those companies keep:</b> as their sites said in December 2026, Anthropic <a href="https://privacy.claude.com/en/articles/7996866-how-long-do-you-store-my-organization-s-data">deletes what comes through an API key within 30 days</a>, and keeps it longer if it broke their rules. OpenAI <a href="https://developers.openai.com/api/docs/guides/your-data">keeps its logs up to 30 days</a>. Neither trains its models on what comes through a key unless you agree. Their computers may be in another country.</li>
<li><b>With a ChatGPT plan, it is different:</b> the settings of your ChatGPT account apply. On personal plans such as Plus and Pro, OpenAI <a href="https://help.openai.com/en/articles/11369540-using-codex-with-your-chatgpt-plan">may use what is sent to improve its models</a>, unless you turn that off in ChatGPT’s data controls. That includes the pictures of your screen, so check that setting before you start.</li>
<li><b>To OpenAI, when you sign in with ChatGPT:</b> the name Kitte and a random number for this installation, so that you can see and limit it in ChatGPT. Kitte gets back your email address, to show which account is in use, and the sign-in itself.</li>
<li><b>Claude Code and Codex</b> are programs of those companies, and may also send them reports of their own, such as errors.</li>
<li><b>While Kitte listens:</b> the text of sentences it hears goes to that brain too, to tell whether they were meant for Kitte. That can include other people in the room. Kitte listens only after you turn it on.</li>
<li><b>To Apple, on a Mac:</b> macOS turns speech into text. When Kitte listens all the time and your Mac can do it for your language, this happens on the Mac. Otherwise the recording may be processed by Apple.</li>
<li><b>On Windows,</b> the sound stays on the PC. The files that turn speech into text are downloaded once for each language, from Hugging Face.</li>
<li><b>To search and web sites:</b> when something has to be looked up, the brain searches for it. If it cannot, Kitte sends the search words to DuckDuckGo and opens a few of the results.</li>
<li><b>To GitHub:</b> a released copy of Kitte asks GitHub a few times a day whether there is a new version. A copy you built yourself does not.</li>
<li><b>The camera:</b> only when you ask to show Kitte something, for a few seconds. The picture goes to the brain.</li>
</ul>
<h2>What stays on your computer</h2>
<ul>
<li>Your last 200 tasks, what Kitte remembers, your settings and a technical log are kept in <code dir="ltr">~/Library/Application Support/Kite</code> on a Mac, and in <code dir="ltr">%APPDATA%\\Kite</code> on Windows. The history is text only. The log normally leaves out the words that were spoken.</li>
<li>Claude Code and Codex keep files of their own about each conversation. Those of Claude Code can include pictures of the screen, and Kitte removes the ones it created after about a day.</li>
<li>Your API key is kept in the Mac’s Keychain or in Windows Credential Manager, and goes only to the company that gave it to you. Remove it in Settings › Advanced › Brain.</li>
<li>A sign-in with ChatGPT is kept in the same place, and goes only to OpenAI. Sign out in the same page of Settings.</li>
<li>Kitte does not store passwords, and does not act in password managers.</li>
</ul>
<h2>Your choices</h2>
<ul>
<li>Stop listening with one click on the kite in the notch, or with Ctrl+Alt+L on Windows. Take back a permission in System Settings › Privacy &amp; Security on a Mac, or in Settings › Privacy &amp; security on Windows.</li>
<li>Tell Kitte to forget something it remembers. To delete everything, remove the key and sign out of ChatGPT in Settings, quit Kitte and delete the folder above.</li>
<li>Close or hide what you do not want sent before you start a task. In the middle of one, say “stop looking”: Kitte takes no more pictures and the task waits, until you say “you can look” or turn listening off and on.</li>
<li>What was already sent to Anthropic or OpenAI is managed in your account there.</li>
</ul>
<h2>Children</h2>
<p>Kitte is not meant for children, and does not knowingly collect information about anyone.</p>
<h2>Questions and changes</h2>
<p>When Kitte changes what it sends or keeps, this page changes with it, and its full history is public in the code. For a question, <a href="{repo}/issues">open an issue on GitHub</a>. Issues are public, so leave personal details out.</p>
"""),
accessibility=dict(title="Accessibility", lead="This site should work for everyone: with a keyboard, with a screen reader, with large text, and without motion.", body="""
<h2>The standard</h2>
<p>The site was built toward WCAG 2.1 at level AA, which also covers the Israeli standard SI 5568. This is our own check, not a certificate from an outside expert.</p>
<h2>What is built in</h2>
<ul>
<li>Everything works with the keyboard, with a clear mark on the item in focus and a link that skips to the content. The Esc key closes every window.</li>
<li>Headings, buttons, pictures and films have names for screen readers. Decoration is hidden from them.</li>
<li>When “Reduce motion” is on in your computer or phone, the page is still. The films can always be paused, and have no sound.</li>
<li>The page fits a phone and enlarged text without scrolling sideways.</li>
</ul>
<h2>The accessibility settings</h2>
<p>The round button at the bottom left of every page opens them: text size, high contrast, shades of gray, highlighted links, a readable font, text spacing, no motion, a large pointer and a reading guide. Your choice is kept in your browser for the next visit.</p>
<h2>What we checked</h2>
<p>On December 24, 2026 we checked every page in both languages in Chrome, at the width of a computer and of a phone: names of controls, headings, color contrast, size of touch targets, keyboard use, enlarged text and reduced motion.</p>
<h2>Known limits</h2>
<ul>
<li>The site has not been fully tested with a screen reader, or by people with disabilities.</li>
<li>The films show Kitte on a screen and have no spoken description. A text description is attached to each part.</li>
<li>Dragging the kite and the cards is only for fun. Nothing on the page depends on it.</li>
<li>GitHub, where the code and the download are, is not ours to fix.</li>
</ul>
<h2>Something does not work?</h2>
<p><a href="{repo}/issues">Tell us on GitHub</a>: which page, what you tried to do, and which browser or assistive tool you use. Kitte is a volunteer project, and accessibility problems come first.</p>
""")),
he=dict(
terms=dict(title="תנאי שימוש", lead="‏Kitte חינם, רץ על המחשב שלך ועובד עם מפתח API משלך או עם מנוי ChatGPT שלך. זה מה שזה אומר מבחינתך.", body="""
<h2>הזכויות שלך בתוכנה</h2>
<p>‏Kitte היא תוכנה חופשית ברישיון <a href="{repo}/blob/main/LICENSE">GPL-3.0</a>. מותר להשתמש בה, ללמוד אותה, לשנות ולהפיץ. מי שמפיץ גרסה משלו מפיץ גם את הקוד שלה, באותו רישיון. הדף הזה מסביר איך Kitte אמור לשמש, ולא מצמצם שום זכות שהרישיון נותן.</p>
<h2>המפתח או המנוי שלך</h2>
<ul>
<li>עם Claude, ‏Kitte עובד רק עם מפתח API משלך מ־Anthropic. הוא לא מבקש את ההתחברות שלך ל־Claude, ולא משתמש בה.</li>
<li>עם Codex אפשר לבחור: מפתח API משלך מ־OpenAI, או מנוי ChatGPT שלך. למנוי מתחברים בדף של OpenAI עצמה, בדרך שהיא יצרה לאפליקציות בקוד פתוח. Kitte אף פעם לא רואה את הסיסמה שלך.</li>
<li>ההסכם על המוח הוא בינך לבין החברה שנתנה את המפתח או את המנוי. עם מפתח משלמים לה לפי שימוש, ולכן כדאי לקבוע באתר שלה מגבלת הוצאה. עם מנוי, מה ש־Kitte עושה נספר במגבלות של המנוי, יחד עם כל שימוש אחר בו. Kitte לא מוסיף עמלה ולא מקבל חלק. המחירים והמגבלות הם שלה.</li>
<li>‏Kitte הוא פרויקט עצמאי, והחברות האלה לא עומדות מאחוריו. הן יכולות לשנות, להגביל או לחסום את החיבור, ואולי גם להגביל או לסגור חשבון שמפר את הכללים שלהן. הבחירה אם ואיך לחבר חשבון היא שלך ובאחריותך.</li>
<li>הכללים שלהן חלים על מה שעושים עם Kitte. ‏Anthropic, עם מפתח: ‏<a href="https://www.anthropic.com/legal/commercial-terms">התנאים המסחריים</a> ו<a href="https://www.anthropic.com/legal/aup">מדיניות השימוש</a>. ‏OpenAI, עם מפתח: ‏<a href="https://openai.com/policies/services-agreement/">הסכם השירותים</a>; עם מנוי ChatGPT: ‏<a href="https://openai.com/policies/terms-of-use/">תנאי השימוש</a>, או ההסכם של הארגון שלך; ותמיד <a href="https://openai.com/policies/usage-policies/">מדיניות השימוש</a>.</li>
<li>משתמשים במפתח או בחשבון ששייכים לך או שקיבלת רשות להשתמש בהם, ולא מעבירים אותם הלאה.</li>
<li>‏Kitte מפעיל את התוכנה Claude Code או Codex שמותקנת במחשב, כמו שהחברה פרסמה אותה. לכל אחת מהן תנאים משלה.</li>
</ul>
<h2>השליטה והאחריות אצלך</h2>
<ul>
<li>‏Kitte לוחץ ומקליד במחשב בשמך. מה שביקשת ומה שאישרת הוא באחריותך, גם כשמשהו נשלח, נקנה או נמחק.</li>
<li>המוח הוא בינה מלאכותית, והוא יכול לטעות. בודקים עובדות, סכומים, שמות וכתובות לפני שמסתמכים עליהם, ושומרים גיבוי של מה שחשוב.</li>
<li>לא נותנים ל־Kitte להחליט לבד בענייני רפואה, משפט, כספים, ביטוח, עבודה, דיור או לימודים. צריך שאדם מוסמך יבדוק, ושמי שמושפע מזה ידע שנעשה שימוש בבינה מלאכותית.</li>
<li>לא משתמשים בו במצב חירום, או במקום שבו טעות יכולה לפגוע במישהו.</li>
<li>כש־Kitte כותב בשמך לאנשים אחרים, לא מציגים אותו כאדם למי ששואל.</li>
</ul>
<h2>אנשים אחרים</h2>
<ul>
<li>על המסך ובחדר יכול להיות מידע על אחרים. משתמשים בו עם Kitte רק אם מותר, ואומרים לאנשים שבסביבה כשהוא מקשיב.</li>
<li>במחשב של העבודה או של הלימודים, שואלים קודם אם מותר להשתמש שם בכלי כזה.</li>
<li>החברות שמאחורי המוחות אוסרות, בין השאר, מעקב אחרי אנשים, פריצה למערכות, הונאה וספאם. הן יכולות לסגור חשבון שמשמש לכך.</li>
</ul>
<h2>גיל</h2>
<p>‏Kitte מיועד לבני 18 ומעלה. ל־Anthropic ול־OpenAI יש כללי גיל משלהן לשירותים שלהן.</p>
<h2>בלי אחריות</h2>
<p>‏Kitte ניתן כמו שהוא, בלי תשלום ובלי אחריות מכל סוג. ככל שהחוק מתיר, מי שבונה אותו לא אחראי לנזק או להפסד מהשימוש בו, כולל קבצים שאבדו, הודעות שנשלחו וחיובים על המוח. סעיפים 15 ו־16 ברישיון אומרים את זה במלואו. זכויות שהחוק לא מאפשר לוותר עליהן נשארות שלך.</p>
<h2>שמות</h2>
<p>‏Kitte הוא פרויקט עצמאי. הוא לא נוצר, אושר או מומן בידי Anthropic,‏ OpenAI,‏ Apple או Microsoft. ‏Claude ו־Claude Code הם סימני מסחר של Anthropic. ‏OpenAI,‏ ChatGPT ו־Codex הם סימני מסחר של OpenAI. ‏Apple,‏ Mac ו־macOS הם סימני מסחר של Apple. ‏Microsoft,‏ Windows ו־Outlook הם סימני מסחר של Microsoft. הם מופיעים כאן רק כדי לומר עם מה Kitte עובד.</p>
<h2>שינויים ושאלות</h2>
<p>אם הדף הזה משתנה, גם התאריך שלמעלה משתנה, וכל נוסח קודם נשאר בהיסטוריה של הפרויקט. שאלות: <a href="{repo}/issues">פותחים פנייה ב־GitHub</a>. הפניות שם פומביות, אז לא כותבים בהן פרטים אישיים.</p>
"""),
privacy=dict(title="פרטיות", lead="ל־Kitte אין שרת ואין חשבונות, והאפליקציה לא מעבירה למי שבונה אותה שום מידע עליך.", body="""
<h2>האתר הזה</h2>
<ul>
<li>אין עוגיות, אין פרסומות, ואין גופנים של חברות אחרות.</li>
<li>הכניסות נספרות על ידי Vercel, החברה שמאחסנת את האתר: איזה דף, מאיזה אתר הגעת, המדינה והעיר, וסוג המכשיר, המערכת והדפדפן. זה נעשה בלי עוגיות. מה שמבדיל בין מבקרים מתחלף בכל יום, ולכן אין מעקב מיום ליום או לאתרים אחרים. אנחנו רואים רק סיכומים, ולא מי נכנס.</li>
<li>שינוי בהגדרות הנגישות, הבחירה בין Mac ל־Windows ובחירת השפה נשמרים בדפדפן שלך בלבד. בכניסה הראשונה הדף בוחר עברית או אנגלית לפי שפות הדפדפן ואזור הזמן של המחשב. שום דבר מזה לא נשלח לשום מקום. ״איפוס הכול״ מוחק את הגדרות הנגישות.</li>
<li>האתר מאוחסן ב־Vercel, שרואה את כתובת הרשת ואת סוג הדפדפן שלך כשהוא שולח את הדף, כמו בכל אתר. הקישורים ל־GitHub מובילים אליו, לפי מדיניות הפרטיות שלו.</li>
</ul>
<h2>מה האפליקציה שולחת, ולמי</h2>
<ul>
<li><b>למוח שבחרת (Claude או Codex):</b> בזמן משימה נשלחים הבקשה, תמונות של המסך, הטקסט והכפתורים שעליו, ומה ש־Kitte זוכר ונוגע למשימה. כל מה שרואים על המסך יכול להיכלל בתמונה. זה עובר עם מפתח ה־API או מנוי ChatGPT שלך, לפי התנאים ומדיניות הפרטיות של Anthropic או OpenAI.</li>
<li><b>טקסט שסימנת:</b> כשמבקשים משהו בזמן שטקסט מסומן, הטקסט הזה נשלח עם הבקשה.</li>
<li><b>״תגיד לי כש…״:</b> ‏Kitte מסתכל על החלון שביקשת כל כמה שניות, גם כשחלון אחר מכסה אותו, ומשווה את התמונות במחשב עצמו. תמונה שהשתנתה נשלחת למוח. זה נגמר כשהדבר קורה, כשאומרים ״תפסיק לעקוב״, או אחרי הזמן שנקבע (שעתיים אם לא נקבע, ועד 10 שעות).</li>
<li><b>״תראה איך אני עושה את זה״:</b> מהרגע הזה ועד שאומרים שסיימו, Kitte רושם על אילו אפליקציות וכפתורים לחצו ומה הוקלד, עם תמונות קטנות כשלכפתור אין שם, ושולח את זה למוח כדי ללמוד את הצעדים. שדות סיסמה, מספרים ארוכים ואפליקציות שהוא אף פעם לא מסתכל בהן נשארים בחוץ. לא להראות לו שום דבר סודי.</li>
<li><b>מה החברות האלה שומרות:</b> לפי האתרים שלהן בדצמבר 2026, Anthropic <a href="https://privacy.claude.com/en/articles/7996866-how-long-do-you-store-my-organization-s-data">מוחקת תוך 30 יום את מה שמגיע דרך מפתח API</a>, ושומרת לזמן ארוך יותר אם הופרו הכללים שלה. OpenAI <a href="https://developers.openai.com/api/docs/guides/your-data">שומרת את היומנים שלה עד 30 יום</a>. שתיהן לא מאמנות מודלים על מה שמגיע דרך מפתח בלי הסכמה שלך. המחשבים שלהן יכולים להיות במדינה אחרת.</li>
<li><b>עם מנוי ChatGPT זה אחרת:</b> חלות ההגדרות של חשבון ChatGPT שלך. במנויים אישיים כמו Plus ו־Pro, ‏OpenAI <a href="https://help.openai.com/en/articles/11369540-using-codex-with-your-chatgpt-plan">יכולה להשתמש במה שנשלח כדי לשפר את המודלים שלה</a>, אלא אם מכבים את זה בהגדרות הנתונים של ChatGPT. זה כולל את תמונות המסך, ולכן כדאי לבדוק את ההגדרה הזאת לפני שמתחילים.</li>
<li><b>ל־OpenAI, כשמתחברים עם ChatGPT:</b> השם Kitte ומספר אקראי של ההתקנה הזאת, כדי שאפשר יהיה לראות ולהגביל אותה ב־ChatGPT. ‏Kitte מקבל בחזרה את כתובת האימייל שלך, כדי להראות איזה חשבון מחובר, ואת ההתחברות עצמה.</li>
<li><b>‏Claude Code ו־Codex</b> הן תוכנות של החברות האלה, וייתכן שהן שולחות אליהן גם דיווחים משלהן, למשל על תקלות.</li>
<li><b>כש־Kitte מקשיב:</b> גם הטקסט של משפטים שהוא שומע נשלח למוח, כדי להבין אם פנו אליו. אלה יכולים להיות גם דברים שאנשים אחרים בחדר אומרים. Kitte מקשיב רק אחרי שמדליקים אותו.</li>
<li><b>ל־Apple, במק:</b> ‏macOS הופך דיבור לטקסט. בהקשבה רצופה, אם המק יודע לעשות את זה בשפה שלך, זה קורה במק עצמו. אחרת ייתכן שההקלטה תעובד אצל Apple.</li>
<li><b>ב־Windows</b> הקול נשאר במחשב. הקבצים שהופכים דיבור לטקסט יורדים פעם אחת לכל שפה, מ־Hugging Face.</li>
<li><b>לחיפוש ולאתרים:</b> כשצריך לברר משהו, המוח מחפש. אם הוא לא מצליח, Kitte שולח את מילות החיפוש ל־DuckDuckGo ופותח כמה מהתוצאות.</li>
<li><b>ל־GitHub:</b> גרסה שהורדה שואלת את GitHub כמה פעמים ביום אם יש גרסה חדשה. גרסה שנבנתה מהקוד לא שואלת.</li>
<li><b>המצלמה:</b> רק כשמבקשים להראות ל־Kitte משהו, לכמה שניות. התמונה נשלחת למוח.</li>
</ul>
<h2>מה נשאר במחשב</h2>
<ul>
<li>‏200 המשימות האחרונות, מה ש־Kitte זוכר, ההגדרות ויומן טכני נשמרים במק בתיקייה <code dir="ltr">~/Library/Application Support/Kite</code>, וב־Windows בתיקייה <code dir="ltr">%APPDATA%\\Kite</code>. ההיסטוריה היא טקסט בלבד. ביומן לא נרשמות, בדרך כלל, המילים שנאמרו.</li>
<li>‏Claude Code ו־Codex שומרים קבצים משלהם על כל שיחה. אצל Claude Code הם יכולים לכלול תמונות מסך, ו־Kitte מוחק את אלה שהוא יצר אחרי יום בערך.</li>
<li>מפתח ה־API שלך נשמר ב־Keychain של המק או ב״מנהל האישורים״ של Windows, ונשלח רק לחברה שנתנה אותו. מסירים אותו בהגדרות › מתקדם › מוח.</li>
<li>התחברות עם ChatGPT נשמרת באותו מקום, ונשלחת רק ל־OpenAI. מתנתקים באותו עמוד בהגדרות.</li>
<li>‏Kitte לא שומר סיסמאות, ולא פועל בתוך מנהלי סיסמאות.</li>
</ul>
<h2>מה בשליטתך</h2>
<ul>
<li>לחיצה אחת על העפיפון בנוטש, או Ctrl+Alt+L ב־Windows, מפסיקה את ההקשבה. הרשאות מבטלים במק בהגדרות המערכת › פרטיות ואבטחה, וב־Windows בהגדרות › פרטיות ואבטחה.</li>
<li>אפשר לבקש מ־Kitte לשכוח משהו. כדי למחוק הכול, מסירים את המפתח ומתנתקים מ־ChatGPT בהגדרות, סוגרים את Kitte ומוחקים את התיקייה שלמעלה.</li>
<li>לפני משימה, כדאי לסגור או להסתיר מה שלא רוצים שיישלח. באמצע משימה אומרים ״תפסיק להסתכל״: Kitte לא מצלם יותר והמשימה מחכה, עד שאומרים ״אפשר להסתכל״ או מכבים ומדליקים את ההקשבה.</li>
<li>מה שכבר נשלח ל־Anthropic או ל־OpenAI מנוהל בחשבון שלך אצלן.</li>
</ul>
<h2>ילדים</h2>
<p>‏Kitte לא מיועד לילדים, ולא אוסף ביודעין מידע על אף אחד.</p>
<h2>שאלות ושינויים</h2>
<p>כשמשתנה מה ש־Kitte שולח או שומר, גם הדף הזה משתנה, וכל ההיסטוריה שלו גלויה בקוד. לשאלה, <a href="{repo}/issues">אפשר לפתוח פנייה ב־GitHub</a>. הפניות גלויות לכולם, אז עדיף בלי פרטים אישיים.</p>
"""),
accessibility=dict(title="הצהרת נגישות", lead="האתר הזה צריך לעבוד לכולם: עם מקלדת, עם קורא מסך, עם טקסט גדול ובלי תנועה.", body="""
<h2>התקן</h2>
<p>האתר נבנה לפי הנחיות WCAG 2.1 ברמה AA, שכוללות גם את דרישות התקן הישראלי ת״י 5568. זו בדיקה שלנו, ולא אישור של מומחה חיצוני.</p>
<h2>מה מובנה באתר</h2>
<ul>
<li>הכול עובד במקלדת, עם סימון ברור של הרכיב הפעיל וקישור שמדלג לתוכן. המקש Esc סוגר כל חלון.</li>
<li>לכותרות, לכפתורים, לתמונות ולסרטונים יש שמות לקוראי מסך. קישוטים מוסתרים מהם.</li>
<li>כש״הפחתת תנועה״ פועלת במחשב או בטלפון, הדף עומד במקום. את הסרטונים תמיד אפשר להשהות, ואין בהם קול.</li>
<li>הדף מתאים לטלפון ולטקסט מוגדל בלי גלילה הצידה.</li>
</ul>
<h2>הגדרות הנגישות</h2>
<p>הכפתור העגול משמאל למטה, בכל דף, פותח אותן: גודל טקסט, ניגודיות גבוהה, גווני אפור, הדגשת קישורים, גופן קריא, ריווח טקסט, עצירת תנועה, סמן גדול וסרגל קריאה. הבחירה נשמרת בדפדפן לביקור הבא.</p>
<h2>מה בדקנו</h2>
<p>ב־24 בדצמבר 2026 בדקנו את כל הדפים בשתי השפות ב־Chrome, ברוחב של מחשב ושל טלפון: שמות של כפתורים, כותרות, ניגודיות צבעים, גודל אזורי מגע, שימוש במקלדת, טקסט מוגדל והפחתת תנועה.</p>
<h2>מגבלות ידועות</h2>
<ul>
<li>האתר לא נבדק באופן מלא עם קורא מסך, וגם לא בידי אנשים עם מוגבלות.</li>
<li>הסרטונים מראים את Kitte על המסך ואין בהם תיאור בקול. לכל חלק מצורף תיאור בטקסט.</li>
<li>גרירת העפיפון והכרטיסים היא רק להנאה. שום דבר בדף לא תלוי בה.</li>
<li>‏GitHub, ששם נמצאים הקוד וההורדה, לא בשליטתנו.</li>
</ul>
<h2>משהו לא עובד?</h2>
<p><a href="{repo}/issues">אפשר לספר לנו ב־GitHub</a>: באיזה דף, מה ניסית לעשות, ובאיזה דפדפן או כלי עזר. ‏Kitte הוא פרויקט בהתנדבות, ובעיות נגישות מטופלות ראשונות.</p>
""")))
