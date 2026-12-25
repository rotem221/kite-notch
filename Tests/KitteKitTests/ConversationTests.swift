import Foundation
import Testing
@testable import KitteKit

@Suite struct ConversationTests {
    @Test func hearingChecksGetAQuickYes() {
        #expect(SmallTalk.kind("אתה שומע אותי?") == .hearingCheck)
        #expect(SmallTalk.kind("שומע אותי") == .hearingCheck)
        #expect(SmallTalk.kind("Can you hear me?") == .hearingCheck)
        #expect(SmallTalk.kind("are you there") == .hearingCheck)
        #expect(SmallTalk.reply("אתה שומע אותי?") == "כן, שומע אותך 👂")
        #expect(SmallTalk.reply("can you hear me") == "Yes, I hear you 👂")
    }

    @Test func greetingsAndThanks() {
        #expect(SmallTalk.kind("היי") == .greeting)
        #expect(SmallTalk.kind("שלום, מה נשמע?") == .greeting)
        #expect(SmallTalk.kind("hey there") == .greeting)
        #expect(SmallTalk.kind("תודה רבה") == .thanks)
        #expect(SmallTalk.kind("thank you") == .thanks)
    }

    @Test func requestsAreNotSmallTalk() {
        #expect(SmallTalk.kind("שלום, תפתח את ספארי") == nil)
        #expect(SmallTalk.kind("תפתח את המחשבון ותחשב 5 כפול 5") == nil)
        #expect(SmallTalk.kind("אתה שומע את המוזיקה שמתנגנת בספוטיפיי עכשיו ברקע?") == nil)
        #expect(SmallTalk.kind("טוב") == nil)
        #expect(!SpeechIntent.isActionable("אתה שומע אותי"))
    }

    @Test func smallTalkFirstThenARequest() {
        var u = UtteranceTracker()
        #expect(u.pause("אתה שומע אותי?") == .smallTalk("כן, שומע אותך 👂"))
        #expect(u.pause("אתה שומע אותי? תפתח") == .none)              // too short yet
        #expect(u.pause("אתה שומע אותי? תפתח את המחשבון") == .startTask("תפתח את המחשבון"))
        #expect(u.pause("אתה שומע אותי? תפתח את המחשבון ותחשב 5*5") == .stillSpeaking("תפתח את המחשבון ותחשב 5*5"))
        #expect(u.end("אתה שומע אותי? תפתח את המחשבון ותחשב 5*5") == .none) // nothing new at the end
        #expect(u.sent == nil) // reset
    }

    @Test func endWithoutPausesIsHandledLikeTypedText() {
        var u = UtteranceTracker()
        #expect(u.end("כן") == .complete("כן"))
        var v = UtteranceTracker()
        #expect(v.end("שומע אותי?") == .smallTalk("כן, שומע אותך 👂"))
        var w = UtteranceTracker()
        _ = w.pause("פתח את ספארי")
        #expect(w.end("פתח את ספארי ותיכנס לווינט") == .finished("פתח את ספארי ותיכנס לווינט"))
    }

    @Test func noEarlyStartWhenTurnedOff() {
        var u = UtteranceTracker()
        #expect(u.pause("פתח את המחשבון", minWords: .max) == .none)
        #expect(u.pause("אתה שומע אותי", minWords: .max) == .smallTalk("כן, שומע אותך 👂"))
    }
}
