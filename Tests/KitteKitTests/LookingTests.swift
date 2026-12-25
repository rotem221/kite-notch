import Testing
@testable import KitteKit

@Suite struct NotLooking {
    @Test(arguments: [
        "תפסיק להסתכל", "תפסיקי להסתכל רגע", "קייט תפסיק להסתכל", "אל תסתכל עכשיו", "תפסיק רגע להסתכל", "תפסיק לראות את המסך",
        "אני מקליד עכשיו פרטי אשראי אז תפסיק להסתכל", "רגע תפסיק להסתכל אני מקליד את כרטיס האשראי שלי", "תפסיק להסתכל על המסך",
        "אל תסתכל על הסיסמה", "תעצום עיניים", "תעצמי את העיניים רגע", "תפסיק להסתכל ותחכה", "לא לראות את המסך", "אל תסתכל כשאני מקליד",
        "stop looking", "stop looking at my screen", "please don't look while I type my card number", "do not look at this", "look away", "close your eyes for a moment", "stop watching my screen",
    ]) func isAskedFor(_ text: String) {
        #expect(VoiceCommands.isStopLooking(text))
        #expect(!VoiceCommands.isLookAgain(text))
        #expect(!VoiceCommands.isStop(text))
        #expect(VoiceCommands.holdsHands(text) == nil)
    }

    @Test(arguments: [
        "אני רוצה להסתכל על התמונות", "תן לי לראות את המסך שלו", "אל תסתכל על הטאב הראשון, תפתח את השני", "תפסיק להסתכל על דירות בתל אביב",
        "אפשר להסתכל", "תסתכל על המסך", "תסתכל איך אני עושה את זה", "תפסיק", "תראה לי את המסך",
        "stop looking for cheap flights", "don't look at the first column", "look at my screen", "you can look", "stop watching the download",
    ]) func isNot(_ text: String) { #expect(!VoiceCommands.isStopLooking(text)) }

    /// In a call or among people only what nobody says to a person counts.
    @Test func inACall() {
        for t in ["תפסיק להסתכל", "רגע תפסיק להסתכל אני מקליד אשראי", "אל תסתכל על המסך", "stop looking"] { #expect(VoiceCommands.isStopLooking(t, plainly: true)) }
        for t in ["אל תסתכל", "אל תסתכל עליי", "תעצום עיניים", "don't look"] { #expect(!VoiceCommands.isStopLooking(t, plainly: true)) }
    }

    @Test func lookingAgain() {
        for t in ["אפשר להסתכל", "עכשיו אפשר להסתכל", "את יכולה להסתכל", "תסתכל שוב", "תחזור להסתכל", "you can look now"] {
            #expect(VoiceCommands.isLookAgainPlainly(t)); #expect(VoiceCommands.isLookAgain(t))
        }
        #expect(!VoiceCommands.isLookAgainPlainly("אולי אפשר להסתכל על המסמך ששלחתי לך"))
        #expect(!VoiceCommands.isLookAgainPlainly("תמשיך"))
    }
}

@Suite struct HardToHear {
    @Test func isSaidSoonOnlyToWhoeverSpeaksToKitte() {
        #expect(HearingTrouble.later(voice: 3, toKitte: true, room: -30) == nil)
        #expect(HearingTrouble.later(voice: 4, toKitte: true, room: -30) == .noise)
        #expect(HearingTrouble.later(voice: 4, toKitte: true, room: -55) == .faint)
        #expect(HearingTrouble.later(voice: 8, toKitte: false, room: -30) == nil)
        #expect(HearingTrouble.later(voice: 15, toKitte: false, room: -30) == .noise)
    }
}
