using System.Reactive.Linq;
using Naqel.Contracts;
using Naqel.Plugins;
using ReactiveUI.Reactive;
using ReactiveUI.SourceGenerators;

namespace Naqel.Presentation;

/// <summary>
/// A plugin's question, as a dialog asks it: a text, a secret, a choice, a confirmation, a page to open, or a captcha
/// to solve.
/// </summary>
public sealed partial class QuestionViewModel : ViewModel
{
    private readonly INaqel _naqel;
    private readonly IDesktopServices _services;
    private readonly IObservable<bool> _canSubmit;
    private readonly IObservable<bool> _canOpenUrl;

    internal QuestionViewModel(INaqel naqel, IDesktopServices services, InteractionInfo question, string? jobName)
    {
        _naqel = naqel;
        _services = services;
        Question = question;
        JobName = jobName;
        Answer = question.Request.Choices.Count > 0 ? question.Request.Choices[0] : "";

        // A confirmation is answered by the button alone; everything else needs an answer typed or chosen
        _canSubmit = Kind == InteractionKind.Confirm
            ? Observable.Return(true)
            : this.WhenAnyValue(static x => x.Answer).Select(static answer => !string.IsNullOrWhiteSpace(answer));
        _canOpenUrl = Observable.Return(question.Request.Url != null);
        ShowErrorsOf(SubmitCommand, DeclineCommand, OpenUrlCommand);
    }

    /// <summary>The question.</summary>
    public InteractionInfo Question { get; }

    /// <summary>Its id.</summary>
    public string Id => Question.Id;

    /// <summary>What kind of answer it needs.</summary>
    public InteractionKind Kind => Question.Request.Kind;

    /// <summary>What's asked.</summary>
    public string Title => Question.Request.Title;

    /// <summary>More about it, or <c>null</c>.</summary>
    public string? Message => Question.Request.Message;

    /// <summary>
    /// The job it's about, or <c>null</c> for one that isn't about a job, such as signing in, or whose job isn't listed
    /// yet: a question can come before the event that adds its job, and the name follows when it does.
    /// </summary>
    [Reactive]
    public partial string? JobName { get; internal set; }

    /// <summary>The choices, for a choice.</summary>
    public IReadOnlyList<string> Choices => Question.Request.Choices;

    /// <summary>The page to open, or <c>null</c>.</summary>
    public Uri? Url => Question.Request.Url;

    /// <summary>The image to show, such as a captcha, or empty.</summary>
    public ReadOnlyMemory<byte> Image => Question.Request.Image;

    /// <summary>Whether it needs text typed.</summary>
    public bool NeedsText => Kind is InteractionKind.Text or InteractionKind.Captcha or InteractionKind.OpenUrl;

    /// <summary>Whether it needs a secret typed.</summary>
    public bool NeedsSecret => Kind == InteractionKind.Secret;

    /// <summary>Whether it's answered by picking one of its choices.</summary>
    public bool NeedsChoice => Kind == InteractionKind.Choice;

    /// <summary>Whether it has a page to open.</summary>
    public bool HasUrl => Url != null;

    /// <summary>Whether it shows an image.</summary>
    public bool HasImage => !Image.IsEmpty;

    /// <summary>The answer as typed or chosen.</summary>
    [Reactive]
    public partial string Answer { get; set; }

    [ReactiveCommand(CanExecute = nameof(_canOpenUrl))]
    private Task OpenUrlAsync() => Url == null ? Task.CompletedTask : _services.OpenUrlAsync(Url);

    [ReactiveCommand(CanExecute = nameof(_canSubmit))]
    private Task SubmitAsync() =>
        _naqel.Interactions.AnswerAsync(Id, Kind == InteractionKind.Confirm ? new InteractionAnswer("yes") : new InteractionAnswer(Answer));

    [ReactiveCommand]
    private Task DeclineAsync() => _naqel.Interactions.AnswerAsync(Id, InteractionAnswer.Declined);
}

/// <summary>
/// A question Naqel's own UI asks before doing something that can't be undone.
/// </summary>
public sealed partial class ConfirmationViewModel(string title, string message) : ReactiveObject
{
    private readonly TaskCompletionSource<bool> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What's asked.</summary>
    public string Title { get; } = title;

    /// <summary>What happens.</summary>
    public string Message { get; } = message;

    internal Task<bool> Answer => _answer.Task;

    [ReactiveCommand]
    private void Yes() => _answer.TrySetResult(true);

    [ReactiveCommand]
    private void No() => _answer.TrySetResult(false);
}
