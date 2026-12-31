namespace CairnHistory;

/// <summary>The runs, one below the other (<see cref="RunTable"/>) or as faces side by side (<see cref="RunGrid"/>).</summary>
internal abstract class RunView(string name, Godot.Control? head = null) : TileView<LocalRun>(name, Texts.Get("screen.title"), head)
{
    protected RunSort Sort { get; private set; }

    /// <summary>The run whose page was open last.</summary>
    private LocalRun? _open;

    public void Show(IReadOnlyList<LocalRun> runs, RunSort sort, string empty)
    {
        Sort = sort;
        Show(runs, empty);
    }

    public void Mark(LocalRun? open)
    {
        _open = open;
        Repaint();
    }

    protected override bool Same(LocalRun one, LocalRun other) => one.File == other.File;
    protected override bool IsMarked(LocalRun its) => its.File == _open?.File;
}
