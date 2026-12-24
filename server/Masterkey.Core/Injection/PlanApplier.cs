namespace Masterkey.Core.Injection;

/// <summary>套用計畫的目標。每個方法完成修改並回傳反向操作；已存在時回傳空操作（冪等）。</summary>
public interface IPlanTarget
{
    Action CreateGhost(GhostDraft draft);
    Action CreateMasterkey(MasterkeyDraft draft);
    Action AddFilter(FilterAdd add);
    Action AddConflict(ConflictAdd add);
}

public sealed record ApplyResult(bool Success, int FailedStep, Exception? Exception)
{
    public Warning? Error => Success ? null : new("MK-S005", Severity.Error, $"injection failed at step {FailedStep}; rolled back");
}

/// <summary>依序套用，任一步例外時反向執行 undo stack。</summary>
public static class PlanApplier
{
    public static ApplyResult Apply(InjectionPlan plan, IPlanTarget target)
    {
        var steps = new List<Func<Action>>();
        if (plan.Drafts is { } d)
        {
            steps.Add(() => target.CreateGhost(d.Ghost));
            steps.Add(() => target.CreateMasterkey(d.Masterkey));
        }
        steps.AddRange(plan.FilterAdds.Select<FilterAdd, Func<Action>>(f => () => target.AddFilter(f)));
        steps.AddRange(plan.ConflictAdds.Select<ConflictAdd, Func<Action>>(c => () => target.AddConflict(c)));
        return Run(steps);
    }

    public static ApplyResult Apply(RefreshPlan plan, IPlanTarget target)
    {
        var steps = new List<Func<Action>>();
        steps.AddRange(plan.FilterAdds.Select<FilterAdd, Func<Action>>(f => () => target.AddFilter(f)));
        steps.AddRange(plan.ConflictAdds.Select<ConflictAdd, Func<Action>>(c => () => target.AddConflict(c)));
        return Run(steps);
    }

    private static ApplyResult Run(List<Func<Action>> steps)
    {
        var undo = new Stack<Action>();
        for (var i = 0; i < steps.Count; i++)
        {
            try
            {
                undo.Push(steps[i]());
            }
            catch (Exception e)
            {
                while (undo.Count > 0) undo.Pop()();
                return new ApplyResult(false, i + 1, e);
            }
        }
        return new ApplyResult(true, 0, null);
    }
}
