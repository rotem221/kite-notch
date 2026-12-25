import Foundation

/// Did typed text reach the field that has the keyboard? A field that shows
/// something else means the keys went elsewhere (or the app dropped them), and
/// the brain should take another way instead of typing again.
public enum TypingCheck {
    /// Letters and digits only: apps reformat dates, times and spaces.
    static func plain(_ s: String) -> String {
        String(String.UnicodeScalarView(s.lowercased().unicodeScalars.filter { CharacterSet.alphanumerics.contains($0) }))
    }

    /// true: the field does not hold the text. false: it does. nil: cannot tell.
    public static func missed(typed: String, fieldValue: String?) -> Bool? {
        guard let fieldValue, !typed.contains(where: \.isNewline), !typed.contains("\t"),
              !fieldValue.contains("\u{FFFC}") else { return nil } // (a name turned into a chip)
        let want = plain(typed)
        guard want.count >= 2 else { return nil }
        return !plain(fieldValue).contains(String(want.suffix(12)))
    }
}
