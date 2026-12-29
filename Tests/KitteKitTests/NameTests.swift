import Testing
@testable import KitteKit

/// What Kitte says of its own name: a Hebrew answer once spelled it "קיטה".
@Suite struct NameTests {
    @Test func everyPromptThatAnswersSaysTheName() {
        #expect(SystemPrompt.name.contains("קייט"))
        #expect(SideQuestion.systemPrompt(task: "x").contains(SystemPrompt.name))
        #expect(SystemPrompt.build(contextNotes: [], displays: [], activeIndex: 0).contains(SystemPrompt.name))
    }
}
