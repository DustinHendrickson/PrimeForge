using Xunit;

namespace PrimeForge.Tests.Unit;

/// <summary>The demo chat: the sidecar loop end to end, with a scripted model standing in for Claude or Ollama.</summary>
[Trait("Category", "Unit")]
public class ChatServiceTests
{
    private const string Penguins = "Birds can fly. Penguins are birds. Penguins cannot fly. Pingu is a penguin.";

    /// <summary>Replies with the next scripted line and records what it was sent.</summary>
    private sealed class ScriptedModel : ILlmClient
    {
        private readonly Queue<string> _replies;

        public ScriptedModel(params string[] replies) => _replies = new Queue<string>(replies);

        public string Provider => LlmProviders.Claude;
        public string? System { get; private set; }
        public List<IReadOnlyList<LlmMessage>> Calls { get; } = new();
        public string? Failure { get; set; }

        public Task<string> ReplyAsync(LlmSettings settings, string system, IReadOnlyList<LlmMessage> messages, CancellationToken cancellationToken)
        {
            System = system;
            Calls.Add(messages.Select(m => new LlmMessage { Role = m.Role, Text = m.Text }).ToList());
            if (Failure != null) throw new LlmException(Failure);
            return Task.FromResult(_replies.Dequeue());
        }
    }

    private static ChatService Chat(TestGraph g, ScriptedModel? model = null) =>
        new(g.Sidecar, g.Repository, g.Config, model == null ? [] : [model]);

    private static Task<ChatTurn> Say(ChatService chat, string text, string speaker = ChatSpeakers.User) =>
        chat.SendAsync(new ChatRequest { ConversationId = "demo", Text = text, Speaker = speaker });

    [Fact]
    public async Task WithoutAModel_PrimeForgeAnswersAlone()
    {
        var g = new TestGraph();
        var chat = Chat(g);

        var taught = await Say(chat, Penguins);
        Assert.All(taught.User!.Sentences, s => Assert.Equal(TurnActions.Remembered, s.Action));
        Assert.Null(taught.Reply);
        Assert.Null(taught.Model);
        Assert.Null(taught.Error);

        var asked = await Say(chat, "Can Pingu fly?");
        var answer = Assert.Single(asked.User!.Sentences).Answer!;
        Assert.Equal(Verdicts.No, answer.Verdict);
    }

    [Fact]
    public async Task TextTypedAsTheLlm_IsCheckedAsTheModelsTurn()
    {
        var g = new TestGraph();
        var chat = Chat(g);
        await Say(chat, Penguins);

        var turn = await Say(chat, "Pingu can fly. Pingu has a red hat.", ChatSpeakers.Llm);

        Assert.Null(turn.User);
        Assert.Equal(new[] { TurnActions.HeldBack, TurnActions.Remembered }, turn.Model!.Sentences.Select(s => s.Action));
        var hat = await g.RequiredEdge("Pingu", "HAS", "hat");
        Assert.Equal(g.Config.LlmReliability, hat.Confidence, 6);
    }

    [Fact]
    public async Task WithAModel_ThePromptCarriesMemory_AndTheReplyIsChecked()
    {
        var g = new TestGraph();
        var model = new ScriptedModel("Pingu is a penguin.", "Pingu can fly.");
        var chat = Chat(g, model);
        chat.UpdateSettings(new LlmSettingsUpdate { Provider = LlmProviders.Claude });

        var first = await Say(chat, Penguins);
        Assert.Equal("Pingu is a penguin.", first.Reply!.Text);
        Assert.Equal(TurnActions.Echoed, Assert.Single(first.Model!.Sentences).Action);
        Assert.Equal(ChatService.SystemPrompt, model.System);

        var second = await Say(chat, "Can Pingu fly?");
        // The question reaches the model with PrimeForge's answer beside it, after the whole conversation so far
        var sent = model.Calls[1];
        Assert.Equal(new[] { "user", "assistant", "user" }, sent.Select(m => m.Role));
        Assert.StartsWith("Can Pingu fly?\n\n<primeforge_memory>\n", sent[2].Text);
        Assert.Contains("Can Pingu fly? → No", sent[2].Text);
        Assert.Equal(second.User!.Grounding.Trim(), second.Reply!.Grounding);

        // The model contradicts memory: shown, held back, not remembered
        Assert.Equal(TurnActions.HeldBack, Assert.Single(second.Model!.Sentences).Action);
        Assert.Equal(Verdicts.No, (await g.Ask("Can Pingu fly?")).Verdict);
    }

    [Fact]
    public async Task AFailedModelCall_IsReported_AndTheUsersMessageStillRead()
    {
        var g = new TestGraph();
        var model = new ScriptedModel { Failure = "Claude needs an API key." };
        var chat = Chat(g, model);
        chat.UpdateSettings(new LlmSettingsUpdate { Provider = LlmProviders.Claude });

        var turn = await Say(chat, "Rex is a dog.");

        Assert.Equal("Claude needs an API key.", turn.Error);
        Assert.Null(turn.Reply);
        Assert.Equal(TurnActions.Remembered, Assert.Single(turn.User!.Sentences).Action);
    }

    [Fact]
    public async Task History_StartsWithTheUser_AndJoinsMessagesFromOneSide()
    {
        var g = new TestGraph();
        var model = new ScriptedModel("Noted.");
        var chat = Chat(g, model);
        await Say(chat, "Pingu is happy.", ChatSpeakers.Llm);
        await Say(chat, "Rex is a dog.");
        chat.UpdateSettings(new LlmSettingsUpdate { Provider = LlmProviders.Claude });

        await Say(chat, "Rex is brown.");

        var sent = Assert.Single(model.Calls);
        var message = Assert.Single(sent);
        Assert.Equal("user", message.Role);
        Assert.StartsWith("Rex is a dog.", message.Text);
        Assert.Contains("\n\nRex is brown.", message.Text);
    }

    [Fact]
    public async Task Memory_ListsSourcedFacts_HidesBackgroundKnowledge_AndResets()
    {
        var g = new TestGraph();
        var chat = Chat(g);
        await Say(chat, Penguins);
        g.Clock.Advance(TimeSpan.FromMinutes(1));
        await Say(chat, "Pingu has a red hat.", ChatSpeakers.Llm);

        var view = await chat.MemoryAsync(includeBackground: false, limit: 100);
        Assert.True(view.CanReset);
        Assert.Contains(view.Facts, f => f.Line == "IS: {Pingu, penguin}" && f.Sources.Single().Id == "user");
        var hat = Assert.Single(view.Facts, f => f.Line == "HAS: {Pingu, hat}");
        Assert.Equal(g.Config.LlmReliability, hat.Sources.Single().Reliability);
        Assert.DoesNotContain(view.Facts, f => f.Background);
        Assert.DoesNotContain(view.Facts, f => f.From.StartsWith("story:") || f.EdgeId.StartsWith("story:"));
        // Most recently used first
        Assert.Equal("assistant", view.Facts[0].Sources[0].Id);

        var everything = await chat.MemoryAsync(includeBackground: true, limit: 100);
        Assert.Equal(view.Facts.Count + view.Hidden, everything.Facts.Count);
        Assert.Contains(everything.Facts, f => f.Background && f.Sources.All(s => s.Id == "lexicon"));

        // A search covers all of memory, past the limit, and every word must match
        var hats = await chat.MemoryAsync(includeBackground: false, limit: 1, query: "pingu  HAT");
        Assert.Equal("HAS: {Pingu, hat}", Assert.Single(hats.Facts).Line);

        Assert.True(chat.Reset());
        Assert.Empty((await chat.MemoryAsync(includeBackground: true, limit: 100)).Facts);
        Assert.Equal(Verdicts.Unknown, (await g.Ask("Can Pingu fly?")).Verdict);
    }

    [Fact]
    public void Settings_NeverReturnTheKey_AndRejectUnknownChoices()
    {
        var chat = Chat(new TestGraph());

        var view = chat.UpdateSettings(new LlmSettingsUpdate { Provider = LlmProviders.Claude, ClaudeApiKey = " sk-ant-test " });
        Assert.Equal("pasted", view.ClaudeKey);
        Assert.DoesNotContain(typeof(LlmSettingsView).GetProperties(), p => p.Name.Contains("ApiKey"));

        Assert.NotEqual("pasted", chat.UpdateSettings(new LlmSettingsUpdate { ClaudeApiKey = "" }).ClaudeKey);
        Assert.Throws<ArgumentException>(() => chat.UpdateSettings(new LlmSettingsUpdate { Provider = "gpt" }));
        Assert.Throws<ArgumentException>(() => chat.UpdateSettings(new LlmSettingsUpdate { ClaudeModel = "claude-2" }));
        Assert.Equal(LlmProviders.Claude, chat.Settings().Provider);
    }
}
