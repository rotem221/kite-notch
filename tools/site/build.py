#!/usr/bin/env python3
"""Writes the web site in both languages: the page itself, privacy and accessibility.

The words of the page live here and those of the other two in words.py. The page
is in page.html, the other two in doc.html, and what they share in parts.html.
The look is in site/style.css, the motion in site/motion.css and site/app.js, and
the menu and the accessibility settings in site/common.js. The pictures and the film come from tools/make_film.sh.

What differs between a Mac and a PC is written once, side by side: [[for the Mac|for Windows]].
The visitor's own computer is chosen in site/common.js, and the switch in the first screen changes it.
The Windows films come from tools/windows-film.
"""
import html, pathlib, re, shutil, sys
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from words import docs, updated

here = pathlib.Path(__file__).resolve().parent
root = here.parent.parent
site = root / "site"
repo = "https://github.com/rotem221/kite-notch"
address = "https://kitte.app/"  # the public address of the site: the only place to change it

# The files of the release as they are called now. The next ones are Kitte.dmg and Kitte-Setup.exe.
files = ("Kite.dmg", "Kite-Setup.exe")

windows_ready = True  # False hides the download of Kitte-Setup.exe behind "coming soon"

tests = sum(len(re.findall(r"@Test\b", f.read_text(encoding="utf8"), re.M)) for f in (root / "Tests").rglob("*.swift"))
lines = sum(len(f.read_text(encoding="utf8").splitlines()) for f in (root / "Sources").rglob("*.swift")) // 1000 * 1000
windows = [f for part in ("App", "Core", "Tests") for f in (root / "Windows" / part).rglob("*.cs") if not {"obj", "bin"} & set(f.parts)]
win_tests = sum(len(re.findall(r"^ *\[Test", f.read_text(encoding="utf8"), re.M)) for f in windows)
win_lines = sum(len(f.read_text(encoding="utf8").splitlines()) for f in windows if "Tests" not in f.relative_to(root).parts) // 1000 * 1000

chapters = ["ask", "work", "approve", "draw"]

en = dict(
    home="", menu="Menu", privacy="Privacy", terms="Terms of use", statement="Accessibility", ease="Accessibility settings", licence="License", to_top="Back to the top", ease_reset="Reset everything", report="Report a problem",
    size="Text size", size_names=["Regular text", "Large text", "Very large text"],
    switch_words=[("High contrast", "Black on white, clear edges"), ("Shades of gray", "The page without color"), ("Highlight links", "Every link stands out"), ("Readable font", "A plain, simple typeface"), ("Text spacing", "More room between letters and lines"), ("Stop motion", "No animation, and the films wait"), ("Large pointer", "A bigger mouse pointer"), ("Reading guide", "A bar that follows the pointer")],
    lang="en", dir="ltr", font="bricolage", root="", other_lang="he", other_href="he/index.html", other_name="עברית", details="docs/DETAILS.en.md",
    title="Kitte: talk to your computer",
    description="An open source assistant for Mac and Windows. It sees the screen, clicks and types with a pointer of its own, and asks before it sends, pays or deletes.",
    skip="Skip to the content", nav_safety="Safety", nav_how="How it works", nav_source="Open source",
    h1="<span>Talk to your [[Mac|PC]].</span> <span>It does the work.</span>",
    lead="Kitte lives in the [[notch|taskbar]]. It sees what is open, clicks and types with a pointer of its own, and checks that it worked.",
    computer="Your computer", download="Download for Mac", download_win="Download for Windows", soon="Windows: coming soon", send="Send it to my computer", sent="Link copied", view_code="View the code",
    needs="Free and open source. [[macOS 26 or later, Apple silicon.|" + ("The first version for Windows. " if windows_ready else "The Windows version is still being tested. ") + "Windows 10 or 11, on Intel, AMD or Arm.]] Works with Claude through your own API key, or with Codex through your ChatGPT plan or a key.",
    tabs_label="Parts of the film", pause="Pause", play="Play", watch="Watch the film", close="Close",
    film_note="[[Drawn from Kitte’s own interface with made-up content, and faster than real life. The cat is a real drawing by the Claude brain, at three times its speed.|Drawn after Kitte on Windows 11, with made-up content, and faster than real life. The cat is a real drawing by the Claude brain, sped up.]]",
    chapters=[("Ask", "Someone [[clicks the kite in the notch|presses Ctrl, Alt and L]] and asks out loud to split 1,240 dollars between five friends. A card answers: $248 each."),
              ("Work", "Kitte reads four emails with its own pointer and turns each one into a task."),
              ("Approve", "Kitte writes a message to Dana, then waits for approval before it sends."),
              ("Draw", "Kitte draws a cat, stroke by stroke.")],
    cards_h="Answers you can read from across the room",
    cards_p="Kitte answers on the screen, not out loud: one big line, a short list, a table. Drag a card out of the way, or pin it.",
    card_table="A card with a table of orders over $500", card_list="A card that sums up sorted emails", card_steps="A card with three steps for adding a printer",
    say_table="Which orders are over $500?", say_list="Sort my email", say_steps="How do I add a printer?",
    ask_q="Send the message to Dana?", approve="Approve", deny="Deny", or_say="or say “yes” / “no”", ask_yes="Sent to Dana", ask_no="OK, I didn’t send it",
    more_h="Four more things to say",
    more=[("Draw while I explain", "Talk to your class, your viewers or a friend. Kitte works in the open app while you speak, and leaves side talk out."),
        ("Make it shorter", "Select some text first. The new version takes its place. Fixing and translating work the same way."),
          ("Tell me when the download is done", "Go on with your work. Kitte keeps an eye on that window and tells you when it happens."),
          ("Watch how I make a report", "Do it once while Kitte watches, then say “I’m done”. Next time, just ask for it.")],
    more_films=["Someone explains how rain is made, and Kitte draws the sun, the sea and a cloud [[on a whiteboard|in Paint]] while they speak.", "Text is selected, someone says “make it shorter”, and a shorter version takes its place. Then it is translated.", "Someone asks to be told when a download is done, writes a shopping list meanwhile, and a card says the download is done.", "Someone shows how they make a report with three clicks. Then Kitte makes the next one by itself."],
    more_p="Not sure what to ask? Say “What can you do?” and Kitte plays a short guide on your screen.",
    safe_h="It asks first",
    safe_p="Before it sends, pays or deletes, Kitte stops and waits for you. Answer with a click or out loud. How often it asks is up to you, in Settings.",
    safe=[("Stop it any time", "Press Esc twice, click the stop button, or say “stop”."), ("Its own pointer", "You always see where Kitte is and what it is about to click."),
          ("Passwords are yours", "Kitte is not meant to type them, and it stays out of password managers."), ("It can be wrong", "It is an AI. Read before you approve.")],
    how_h="One loop, until it is done", how_p="The brain thinks and the app acts. The brain never touches your [[Mac|PC]]: it suggests a step, and Kitte checks whether that step is allowed.",
    steps=[("Sees", "A picture of the screen, and the buttons on it."), ("Decides", "The brain picks one next step."), ("Acts", "Kitte clicks and types."), ("Checks", "Did it work? If not, it tries another way.")],
    leaves_h="What leaves your [[Mac|PC]]", leaves_p="During a task, your request, any text you selected and pictures of the screen go to the brain you chose. So do pictures of a window you asked Kitte to watch, and what you do while you show it something. While Kitte listens, sentences it hears go there too, to tell whether they were meant for Kitte. <a href=\"privacy.html\">The full list</a>",
    stays_h="What stays on it", stays_p="Your history, what Kitte remembers, your settings and the activity log. There is no Kitte server and no Kitte account.",
    brain_h="An API key, or your ChatGPT plan", brain_p="Kitte thinks with Claude, through an API key you make at Anthropic. Prefer Codex? Use your ChatGPT plan, or a key from OpenAI. <a href=\"https://help.openai.com\">Learn more about ChatGPT plans</a>",
    keys=[("With a ChatGPT plan", "Choose Codex, and approve on OpenAI’s page in the browser. There is no key to make, and it counts towards the limits of your plan."), ("With a key", "Make one on <a href=\"https://platform.claude.com/settings/keys\">Anthropic’s site</a> or <a href=\"https://platform.openai.com/api-keys\">OpenAI’s</a>, set a spending limit there, and paste it into Kitte. You pay them for what you use, and nothing to Kitte."), ("Kept on your computer", "The key or the sign-in stays in [[your Mac’s Keychain|Windows Credential Manager]], and goes only to the company that gave it.")],
    brain_p2="It speaks English and Hebrew, and starts in the language of your [[Mac|PC]].", brain_alt="Kitte’s first-run screen, with a choice between Claude and Codex",
    src_h="<span>Read it.</span> <span>Change it.</span> <span>Share it.</span>", src_p="Kitte started as one person’s tool for their own Mac. [[It may be useful on yours too. All of it is here|" + "It now runs on Windows too, and all of it is here" + "]]: the interface, the safety rules, the tests, even the code that drew the film above.",
    stats=[(f"[[{lines:,}|{win_lines:,}]]+", "lines of [[Swift|C#]]"), (f"[[{tests}|{win_tests}]]", "automatic tests"), ("[[0|1]]", "outside [[libraries|library, for hearing speech]]"), ("GPL-3.0", "share your version, share its code")],
    copy="Copy", copied="Copied", link_arch="Read the architecture", link_help="Help build it", link_guide="The full guide",
    faq_h="Good to know",
    faq=[("Is it really free?", "Yes. Kitte costs nothing. The brain is yours: Codex on your ChatGPT plan, or Claude or Codex with an API key, where you pay Anthropic or OpenAI for what you use. Longer tasks cost more, so set a spending limit on their site."),
         ("Can I use my Claude or ChatGPT subscription?", "ChatGPT: yes. Choose Codex, then Continue with ChatGPT, and approve on OpenAI’s own page. Kitte counts towards your plan’s limits, and you can see and limit that in ChatGPT’s settings. Claude: only with an API key, because Anthropic does not let other apps sign in with a Claude plan. Its Max, Ultra and Team plans do include monthly API credits, and those work with a key."),
         ("Will [[macOS|Windows]] block it?", "[[It shouldn’t. Apple has checked Kitte for malware (notarization). The first time, macOS asks whether you want to open an app from the internet, and you choose Open.|It may show “Windows protected your PC”, because the installer is not signed yet. If you got it from the link on this page, choose More info, then Run anyway. Where Smart App Control is on, Windows blocks it with no such button.]]"),
         ("Which permissions does it need?", "[[Screen Recording to see, Accessibility to click and type, and the microphone and speech recognition to hear you. Kitte walks you through each one.|Only the microphone, and only if you want to talk. To understand speech, Kitte downloads about 72 MB once for each language, and the sound stays on your PC. You can also just write.]]"),
         ("[[Does my Mac need a notch?|Where is Kitte on the screen?]]", "[[No. On a screen without one, Kitte draws its own small island at the top.|Wherever you like, and you choose while setting it up: in the taskbar beside the clock, floating above it, where you can drag it, as a small tab at the top, or only when it is needed. With more than one display, it stays on the main one. Ctrl+Alt+L turns the microphone on, and Ctrl+Alt+K opens a line to write in.]]"),
         ("Can I tell it not to look?", "Yes. Say “stop looking”, for example before you type a card number. It stops at once and says so on the screen: no pictures of the screen, and no reading what is on it. Say “you can look”, or turn listening off and on, and it sees again."),
         ("Is it always listening?", "Only when you turn it on. The bars in the [[notch|capsule]] move while it listens, and [[one click on the kite|Ctrl+Alt+L]] stops it.")],
    end_h="Give it some string",
    footer="Copyright 2026 the Kitte authors. Kitte is an independent project under the GPL-3.0, without warranty. It is not made, approved or sponsored by Anthropic, OpenAI, Apple or Microsoft.",
)

he = dict(
    home="", menu="תפריט", privacy="פרטיות", terms="תנאי שימוש", statement="הצהרת נגישות", ease="הגדרות נגישות", licence="רישיון", to_top="חזרה למעלה", ease_reset="איפוס הכול", report="דיווח על בעיה",
    size="גודל הטקסט", size_names=["טקסט רגיל", "טקסט גדול", "טקסט גדול מאוד"],
    switch_words=[("ניגודיות גבוהה", "שחור על לבן, עם קווים ברורים"), ("גווני אפור", "הדף בלי צבע"), ("הדגשת קישורים", "כל קישור בולט"), ("גופן קריא", "אותיות פשוטות וברורות"), ("ריווח טקסט", "יותר מקום בין אותיות ושורות"), ("עצירת תנועה", "בלי אנימציות, והסרטונים ממתינים"), ("סמן גדול", "סמן עכבר מוגדל"), ("סרגל קריאה", "פס שזז עם הסמן")],
    lang="he", dir="rtl", font="rubik-700", root="../", other_lang="en", other_href="../index.html", other_name="English", details="docs/DETAILS.md",
    title="Kitte: מדברים עם המחשב",
    description="עוזר בקוד פתוח למק ול־Windows. הוא רואה את המסך, לוחץ ומקליד עם סמן משלו, ומבקש אישור לפני שליחה, תשלום או מחיקה.",
    skip="דילוג לתוכן", nav_safety="בטיחות", nav_how="איך זה עובד", nav_source="קוד פתוח",
    h1="<span>מדברים עם [[המק|המחשב]].</span> <span>הוא עושה את העבודה.</span>",
    lead="‏Kitte חי [[בנוטש|בשורת המשימות]]. הוא רואה מה פתוח, לוחץ ומקליד עם סמן משלו, ובודק שזה הצליח.",
    computer="המחשב שלך", download="הורדה למק", download_win="הורדה ל־Windows", soon="‏Windows: בקרוב", send="לשלוח למחשב שלי", sent="הקישור הועתק", view_code="לקוד",
    needs="חינם ובקוד פתוח. [[‏macOS 26 ומעלה, Apple silicon.|" + ("הגרסה הראשונה ל־Windows. " if windows_ready else "הגרסה ל־Windows עדיין בבדיקות. ") + "‏Windows 10 או 11, עם מעבד Intel,‏ AMD או Arm.]] עובד עם Claude דרך מפתח API משלך, או עם Codex דרך מנוי ChatGPT שלך או מפתח.",
    tabs_label="חלקי הסרטון", pause="השהיה", play="הפעלה", watch="לסרטון המלא", close="סגירה",
    film_note="[[מצויר מתוך הממשק של Kitte עם תוכן מומצא, ומהיר מהמציאות. החתול הוא ציור אמיתי של המוח Claude, במהירות פי שלושה.|מצויר לפי Kitte ב־Windows 11 עם תוכן מומצא, ומהיר מהמציאות. החתול הוא ציור אמיתי של המוח Claude, בהילוך מהיר.]]",
    chapters=[("שואלים", "[[לחיצה על העפיפון בנוטש|לחיצה על Ctrl,‏ Alt ו־L]] ובקשה בקול לחלק 1,240 שקל בין חמישה חברים. כרטיס עונה: 248 ₪ לכל אחד."),
              ("עובד", "‏Kitte קורא ארבעה מיילים עם סמן משלו והופך כל אחד מהם למשימה."),
              ("מאשרים", "‏Kitte כותב הודעה לדנה, ומחכה לאישור לפני שהוא שולח."),
              ("מצייר", "‏Kitte מצייר חתול, קו אחרי קו.")],
    cards_h="תשובות שרואים מהצד השני של החדר",
    cards_p="‏Kitte עונה על המסך ולא בקול: שורה אחת גדולה, רשימה קצרה או טבלה. אפשר לגרור כרטיס הצידה, או לנעוץ אותו.",
    card_table="כרטיס עם טבלה של הזמנות מעל 500 שקל", card_list="כרטיס שמסכם מיון מיילים", card_steps="כרטיס עם שלושה צעדים לחיבור מדפסת",
    say_table="אילו הזמנות מעל 500 ₪?", say_list="תמיין לי את המיילים", say_steps="איך מחברים מדפסת?",
    ask_q="לשלוח את ההודעה לדנה?", approve="אשר", deny="דחה", or_say="או אמור ״כן״ / ״לא״", ask_yes="ההודעה לדנה נשלחה", ask_no="בסדר, לא שלחתי",
    more_h="עוד ארבעה דברים שאפשר להגיד",
    more=[("תצייר את מה שאני מסביר", "מדברים לכיתה, לצופים או לחבר. ‏Kitte עובד באפליקציה הפתוחה תוך כדי הדיבור, ומשאיר שיחות צד בחוץ."),
        ("תקצר", "קודם מסמנים טקסט. הנוסח החדש נכנס במקומו, וכך גם תיקון ותרגום."),
          ("תגיד לי כשההורדה נגמרת", "ממשיכים לעבוד. ‏Kitte שם עין על החלון הזה ומודיע כשזה קורה."),
          ("תראה איך אני מכין דוח", "עושים את זה פעם אחת מול Kitte ואומרים ״סיימתי״. בפעם הבאה רק מבקשים.")],
    more_films=["מישהו מסביר איך נוצר גשם, ו־Kitte מצייר [[על לוח|בצייר]] שמש, ים וענן תוך כדי ההסבר.", "טקסט מסומן, מישהו אומר ״תקצר״, ונוסח קצר נכנס במקומו. אחר כך הוא מתורגם.", "מישהו מבקש לדעת מתי ההורדה נגמרת, כותב בינתיים רשימת קניות, וכרטיס מודיע שההורדה הסתיימה.", "מישהו מראה איך הוא מכין דוח בשלוש לחיצות. אחר כך Kitte מכין את הבא בעצמו."],
    more_p="לא יודעים מה לבקש? אומרים ״מה אתה יודע לעשות?״, ו־Kitte מריץ על המסך הדרכה קצרה.",
    safe_h="קודם הוא שואל",
    safe_p="לפני שליחה, תשלום או מחיקה, Kitte עוצר ומחכה. עונים בלחיצה או בקול. כמה פעמים הוא ישאל, זה נקבע בהגדרות.",
    safe=[("עוצרים בכל רגע", "‏Esc פעמיים, כפתור העצירה, או פשוט להגיד ״עצור״."), ("סמן משלו", "תמיד רואים איפה Kitte נמצא ועל מה הוא עומד ללחוץ."),
          ("הסיסמאות שלך", "‏Kitte לא אמור להקליד אותן, והוא לא נכנס למנהלי סיסמאות."), ("הוא יכול לטעות", "זו בינה מלאכותית. כדאי לקרוא לפני שמאשרים.")],
    how_h="לולאה אחת, עד שזה גמור", how_p="המוח חושב, האפליקציה פועלת. המוח לא נוגע [[במק|במחשב]]: הוא מציע צעד, ו־Kitte בודק אם הצעד מותר.",
    steps=[("רואה", "תמונה של המסך, והכפתורים שעליו."), ("מחליט", "המוח בוחר צעד אחד."), ("פועל", "‏Kitte לוחץ ומקליד."), ("בודק", "זה הצליח? אם לא, הוא מנסה דרך אחרת.")],
    leaves_h="מה יוצא [[מהמק|מהמחשב]]", leaves_p="בזמן משימה, הבקשה, הטקסט שסימנת ותמונות של המסך נשלחים למוח שבחרת. כך גם תמונות של חלון שביקשת לעקוב אחריו, ומה שעושים בזמן שמראים ל־Kitte משהו. כש־Kitte מקשיב, גם משפטים שהוא שומע נשלחים לשם, כדי להבין אם פנו אליו. <a href=\"privacy.html\">הרשימה המלאה</a>",
    stays_h="מה נשאר בו", stays_p="ההיסטוריה, מה ש־Kitte זוכר, ההגדרות ויומן הפעילות. אין שרת של Kitte ואין חשבון של Kitte.",
    brain_h="מפתח API, או מנוי ChatGPT", brain_p="‏Kitte חושב עם Claude, דרך מפתח API שיוצרים אצל Anthropic. מעדיפים Codex? משתמשים במנוי ChatGPT שלך, או במפתח של OpenAI. <a href=\"https://help.openai.com\">מידע נוסף על מנויי ChatGPT</a>",
    keys=[("עם מנוי ChatGPT", "בוחרים Codex, ומאשרים בדפדפן, בדף של OpenAI. לא צריך ליצור מפתח, והשימוש נספר במגבלות של המנוי."), ("עם מפתח", "יוצרים אותו ב<a href=\"https://platform.claude.com/settings/keys\">אתר של Anthropic</a> או ב<a href=\"https://platform.openai.com/api-keys\">אתר של OpenAI</a>, קובעים שם מגבלת הוצאה, ומדביקים ב־Kitte. משלמים להם לפי שימוש, ול־Kitte לא משלמים כלום."), ("נשמר אצלך במחשב", "המפתח או ההתחברות נשמרים [[ב־Keychain של המק|ב״מנהל האישורים״ של Windows]], ונשלחים רק לחברה שנתנה אותם.")],
    brain_p2="הוא מדבר עברית ואנגלית, ומתחיל בשפה של [[המק|המחשב]].", brain_alt="מסך ההפעלה הראשונה של Kitte, עם בחירה בין Claude ל־Codex",
    src_h="<span>לקרוא.</span> <span>לשנות.</span> <span>לשתף.</span>", src_p="‏Kitte התחיל ככלי אישי של אדם אחד, ואולי יועיל גם לך. [[הכול כאן|" + "הוא עובד עכשיו גם ב־Windows, והכול כאן" + "]]: הממשק, כללי הבטיחות, הבדיקות, ואפילו הקוד שצייר את הסרטון למעלה.",
    stats=[(f"[[{lines:,}|{win_lines:,}]]+", "שורות [[Swift|C#]]"), (f"[[{tests}|{win_tests}]]", "בדיקות אוטומטיות"), ("[[0|1]]", "[[ספריות חיצוניות|ספרייה חיצונית, לשמיעת דיבור]]"), ("GPL-3.0", "משתפים גרסה, משתפים את הקוד שלה")],
    copy="העתקה", copied="הועתק", link_arch="הארכיטקטורה", link_help="לעזור לבנות", link_guide="המדריך המלא",
    faq_h="כדאי לדעת",
    faq=[("זה באמת חינם?", "כן. Kitte לא עולה כלום. המוח הוא שלך: Codex דרך מנוי ChatGPT שלך, או Claude או Codex עם מפתח API, ואז משלמים ל־Anthropic או ל־OpenAI לפי שימוש. משימות ארוכות עולות יותר, ולכן כדאי לקבוע אצלם מגבלת הוצאה."),
         ("אפשר להשתמש במנוי Claude או ChatGPT שלי?", "‏ChatGPT: כן. בוחרים Codex, לוחצים ״המשך עם ChatGPT״ ומאשרים בדף של OpenAI עצמה. השימוש נספר במגבלות של המנוי, ואפשר לראות ולהגביל אותו בהגדרות של ChatGPT. ‏Claude: רק עם מפתח API, כי Anthropic לא מאפשרת לאפליקציות אחרות להתחבר עם מנוי Claude. במנויי Max,‏ Ultra ו־Team שלה יש קרדיט API חודשי, והוא עובד עם מפתח."),
         ("[[macOS|Windows]] יחסום את ההתקנה?", "[[לא אמור לקרות. Apple בדקה את Kitte לתוכנות זדוניות ואישרה אותו. בפעם הראשונה macOS שואל אם לפתוח אפליקציה מהאינטרנט, ובוחרים ״פתח״.|אולי יופיע חלון כחול של Windows שמגן על המחשב, כי קובץ ההתקנה עדיין לא חתום. אם הקובץ הגיע מהקישור בדף הזה, לוחצים על ״מידע נוסף״ ואז על ״הפעל בכל זאת״. במחשב שבו Smart App Control פועל, Windows חוסם בלי כפתור כזה.]]"),
         ("אילו הרשאות צריך?", "[[הקלטת מסך כדי לראות, נגישות כדי ללחוץ ולהקליד, ומיקרופון וזיהוי דיבור כדי לשמוע. Kitte מלווה בכל אחת מהן.|רק מיקרופון, ורק אם רוצים לדבר. כדי להבין דיבור, Kitte מוריד פעם אחת כ־72 מ״ב לכל שפה, והקול נשאר במחשב. אפשר גם רק לכתוב.]]"),
         ("[[צריך מק עם נוטש?|איפה Kitte נמצא על המסך?]]", "[[לא. במסך בלי נוטש, Kitte מצייר לעצמו אי קטן בראש המסך.|איפה שנוח לך, ובוחרים את זה בהגדרה הראשונה: בשורת המשימות ליד השעון, צף מעליה, ואז אפשר לגרור אותו, לשונית קטנה בראש המסך, או רק כשצריך. כשיש יותר ממסך אחד, הוא נשאר במסך הראשי. ‏Ctrl+Alt+L מדליק את המיקרופון, ו־Ctrl+Alt+K פותח שורה לכתיבה.]]"),
         ("אפשר לבקש ממנו לא להסתכל?", "כן. אומרים ״תפסיק להסתכל״, למשל לפני שמקלידים מספר כרטיס. הוא מפסיק מיד וכותב את זה על המסך: בלי תמונות של המסך, ובלי לקרוא מה שכתוב בו. אומרים ״אפשר להסתכל״, או מכבים ומדליקים את ההקשבה, והוא שוב רואה."),
         ("הוא מקשיב תמיד?", "רק כשמדליקים אותו. הפסים [[בנוטש|בקפסולה]] זזים כשהוא מקשיב, [[ולחיצה על העפיפון עוצרת|ו־Ctrl+Alt+L עוצר]] אותו.")],
    end_h="תנו לו קצת חוט",
    footer="זכויות יוצרים 2026, יוצרי Kitte. פרויקט עצמאי ברישיון GPL-3.0, בלי אחריות. הוא לא נוצר, אושר או מומן בידי Anthropic,‏ OpenAI,‏ Apple או Microsoft.",
)

parts = dict(re.findall(r"^=== (\w+)\n(.*?)\n?(?=^=== |\Z)", (here / "parts.html").read_text(encoding="utf8"), re.M | re.S))
pages = []  # every page written, for the site map
switches = [("contrast", '<circle cx="12" cy="12" r="9"/><path d="M12 3a9 9 0 0 1 0 18z" fill="currentColor"/>'), ("gray", '<path d="M12 3s7 7 7 11.5a7 7 0 0 1-14 0C5 10 12 3 12 3z"/>'),
            ("links", '<path d="M10 14a4 4 0 0 0 6 .4l3-3a4 4 0 0 0-5.7-5.7L12 7M14 10a4 4 0 0 0-6-.4l-3 3a4 4 0 0 0 5.7 5.7L12 17"/>'), ("font", '<path d="M4 19 10 5h1l6 14M6.2 14h8.6M18 9v0"/>'),
            ("space", '<path d="M4 5v14M20 5v14M8 12h8M10.5 9.5 8 12l2.5 2.5M13.5 9.5 16 12l-2.5 2.5"/>'), ("motion", '<circle cx="12" cy="12" r="9"/><path d="M10 9v6M14 9v6"/>'),
            ("cursor", '<path d="M6 4v14l3.7-3.4 2.3 5.4 2.5-1.1-2.3-5.2H17z"/>'), ("guide", '<path d="M4 6h16M4 18h16"/><rect x="3" y="10" width="18" height="4" rx="1.5"/>')]

two = re.compile(r"\[\[(.*?)\|(.*?)\]\]", re.S)
def one(text, windows): return two.sub(lambda m: m[1 + windows], text)
def film(media, name, words, size, first, load="none"):
    """A film with the names of both versions: app.js puts on the one that fits."""
    a, b = (html.escape(one(words, w)) for w in (False, True))
    return f'<video muted playsinline preload="{load}" poster="{media}{name}.jpg" src="{media}{name}.mp4"{size} aria-label="{a}" data-poster="{media}win/{name}.jpg" data-src="{media}win/{name}.mp4" data-label="{b}"{" class=on" if first else ""}></video>'

def write(template, v, out):
    # Search engines and shared links need whole addresses.
    path = lambda f: f.relative_to(site).as_posix().removesuffix("index.html")
    twin = (site / out.name) if v["lang"] == "he" else (site / "he" / out.name)
    v = v | dict(here=address + path(out), other_full=address + path(twin))
    pages.append((v["here"], v["other_full"], v["lang"], v["other_lang"]))
    page = (here / template).read_text(encoding="utf8")
    while "{{" in page: page = re.sub(r"\{\{(>?)(\w+)\}\}", lambda m: parts[m[2]] if m[1] else v[m[2]], page)
    page = two.sub(r'<span class="mac">\1</span><span class="win">\2</span>', page)
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(page, encoding="utf8")

def build(w):
    folder = site / ("he" if w["lang"] == "he" else "")
    media = f"{w['root']}media/{w['lang']}/"
    v = {k: x for k, x in w.items() if isinstance(x, str)}
    v |= dict(repo=repo, repo_name=repo.rsplit("/", 1)[1], media=media)
    v |= dict(brain_w="497", brain_h2="617")
    v["share"] = f'<meta property="og:image" content="{address}media/{w["lang"]}/share.jpg">\n'
    v["videos"] = "\n".join("        " + film(media, c, w["chapters"][i][1], "", i == 0, "auto" if i == 0 else "none") for i, c in enumerate(chapters))
    get = f'<a class="btn mac" href="{repo}/releases/latest/download/{files[0]}">{w["download"]}</a>\n    '
    get = f'<button class="btn send" data-done="{w["sent"]}">{w["send"]}</button>\n    ' + get
    v["get"] = get + (f'<a class="btn win" href="{repo}/releases/latest/download/{files[1]}">{w["download_win"]}</a>' if windows_ready else f'<span class="btn win off">{w["soon"]}</span>')
    v["tabs"] = "\n".join(f'      <button{" class=on aria-current=true" if i == 0 else ""}><span>{t}</span></button>' for i, (t, _) in enumerate(w["chapters"]))
    v["more_videos"] = "\n".join("      " + film(media, c, w["more_films"][i], ' width="1280" height="800"', i == 0) for i, c in enumerate(["follow", "text", "tell", "teach"]))
    quote = "״{}״" if w["lang"] == "he" else "“{}”"
    v["more"] = "\n".join(f'      <li{" class=on" if i == 0 else ""}><h3><button aria-pressed="{"true" if i == 0 else "false"}">{quote.format(a)}</button></h3><p><span>{b}</span></p></li>' for i, (a, b) in enumerate(w["more"]))
    v["safe"] = "\n".join(f"    <li><b>{a}</b> {b}</li>" for a, b in w["safe"])
    v["steps"] = "\n".join(f"      <li><h3>{a}</h3><p>{b}</p></li>" for a, b in w["steps"])
    v["keys"] = "\n".join(f"      <li><b>{a}.</b> {b}</li>" for a, b in w["keys"])
    v["stats"] = "\n".join(f'    <div><dt>{b}</dt><dd dir="ltr">{a}</dd></div>' for a, b in w["stats"])
    v["faq"] = "\n".join(f"    <details><summary><span>{a}</span></summary><p>{b}</p></details>" for a, b in w["faq"])
    v["sizes"] = "".join(f'<button type="button" data-size aria-pressed="{"true" if i == 0 else "false"}" aria-label="{n}">{"א" if w["lang"] == "he" else "A"}</button>' for i, n in enumerate(w["size_names"]))
    v["switches"] = "\n".join(f'  <button class="switch" type="button" role="switch" aria-checked="false" data-set="{k}"><svg viewBox="0 0 24 24" aria-hidden="true">{icon}</svg><span><b>{a}</b><small>{b}</small></span><i></i></button>' for (k, icon), (a, b) in zip(switches, w["switch_words"]))
    write("page.html", v, folder / "index.html")
    for name, words in docs[w["lang"]].items():
        other = ("he/" if w["lang"] == "en" else "../") + name + ".html"
        body = re.sub(r"\{repo\}", repo, words["body"].strip())
        write("doc.html", v | dict(home="index.html", other_href=other, updated=updated[w["lang"]], doc_title=words["title"], doc_lead=words["lead"], doc_body=body), folder / (name + ".html"))

build(en)
build(he)
entries = "\n".join(f'<url><loc>{here}</loc><xhtml:link rel="alternate" hreflang="{lang}" href="{here}"/><xhtml:link rel="alternate" hreflang="{other}" href="{twin}"/></url>' for here, twin, lang, other in pages)
(site / "sitemap.xml").write_text(f'<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9" xmlns:xhtml="http://www.w3.org/1999/xhtml">\n{entries}\n</urlset>\n', encoding="utf8")
(site / "robots.txt").write_text(f"User-agent: *\nAllow: /\n\nSitemap: {address}sitemap.xml\n", encoding="utf8")
shutil.copy(root / "docs/media/en/screen-brain.png", site / "media/en/brain.png")
shutil.copy(root / "docs/media/screen-brain.png", site / "media/he/brain.png")
print(f"made the page, terms, privacy and accessibility in both languages ({tests} tests, {lines}+ lines)")
