using System.Globalization;
using System.Text;

namespace FlightCompanion.Instructions;

public enum FinalEntrySource
{
    /// <summary>Set by your sequence and untouched by ATC.</summary>
    Plan,
    /// <summary>Set by ATC where your sequence set nothing, or the same value.</summary>
    Atc,
    /// <summary>Set by ATC and different from what your sequence had: ATC takes priority.</summary>
    AtcOverridesPlan
}

/// <param name="PlanTarget">What your sequence applied in this step before ATC (including carry-over), or null if nothing.</param>
/// <param name="ChangesPlan">Applying the final instruction would change this entry in your sequence.</param>
public sealed record FinalEntry(Instruction Instruction, double Target, bool Linked, FinalEntrySource Source, double? PlanTarget, bool ChangesPlan);

/// <param name="StepNumber">1-based step number in your sequence.</param>
/// <param name="IsNewStep">The step does not exist in your sequence yet: ATC adds it.</param>
public sealed record FinalStep(int StepNumber, bool IsActive, bool IsNewStep, IReadOnlyList<FinalEntry> Entries);

/// <param name="PlanOriginStep">1-based step of your sequence that set the value ATC replaces.</param>
public sealed record AtcConflict(int StepNumber, Instruction Instruction, double PlanTarget, int PlanOriginStep, double AtcTarget);

/// <summary>The comparison of the ATC steps with your sequence, and the final instruction that results from it.</summary>
public sealed record AtcMergeResult(
    IReadOnlyList<FinalStep> Steps,
    IReadOnlyList<AtcConflict> Conflicts,
    bool HasTrackedAtcSteps,
    string PlanSignature)
{
    public bool ChangesPlan => Steps.Any(s => s.Entries.Any(e => e.ChangesPlan));
}

/// <summary>
/// Part 3: compares the ATC steps with the current instruction sequence and builds the final instruction.
/// The ATC steps that carry trackable targets, in order, are compared with the sequence from its active step onward
/// (first ATC step with the active step, the next with the step after, and so on). Where ATC and the sequence apply a
/// different value for the same instruction (carry-over counts), it is a conflict and ATC wins. The sequence itself is
/// never changed by <see cref="Merge"/>; <see cref="TryApply"/> does that, and only when asked.
/// </summary>
public static class AtcMerger
{
    private const double SameWithin = 0.5;

    public static AtcMergeResult Merge(InstructionSequence plan, IReadOnlyList<AtcStep> atcSteps)
    {
        var tracked = atcSteps.Where(s => s.IsTracked).ToList();
        var order = plan.Store.All.Select((instruction, index) => (instruction.Id, index)).ToDictionary(x => x.Id, x => x.index);
        var first = plan.ActiveIndex;
        var last = Math.Max(plan.Count - 1, first + tracked.Count - 1);

        var conflicts = new List<AtcConflict>();
        var steps = new List<FinalStep>();

        for (var m = first; m <= last; m++)
        {
            var existing = m < plan.Count ? plan.GetStep(m) : null;
            var entries = new Dictionary<string, FinalEntry>();

            if (existing is not null)
            {
                foreach (var (id, entry) in existing.Entries)
                {
                    if (plan.Store.Find(id) is { } instruction)
                        entries[id] = new FinalEntry(instruction, entry.Target, entry.Linked, FinalEntrySource.Plan, null, false);
                }
            }

            var j = m - first;
            if (j < tracked.Count)
            {
                foreach (var target in tracked[j].Targets)
                {
                    var instruction = target.Instruction;
                    if (!instruction.TryNormalize(target.Value, out var value, out _)) continue;

                    double? planTarget = null;
                    var origin = 0;
                    if (m < plan.Count)
                    {
                        var resolved = plan.Resolve(m, instruction);
                        planTarget = resolved.Target;
                        origin = resolved.OriginStep ?? 0;
                    }

                    var differs = planTarget is { } p && !Same(instruction, p, value);
                    if (differs) conflicts.Add(new AtcConflict(m + 1, instruction, planTarget!.Value, origin, value));

                    var own = existing?.Get(instruction.Id);
                    var changes = own is null || !Same(instruction, own.Target, value) || own.Linked != target.Linked;
                    entries[instruction.Id] = new FinalEntry(instruction, value, target.Linked,
                        differs ? FinalEntrySource.AtcOverridesPlan : FinalEntrySource.Atc, planTarget, changes);
                }
            }

            steps.Add(new FinalStep(m + 1, m == plan.ActiveIndex, m >= plan.Count,
                entries.Values.OrderBy(e => order.GetValueOrDefault(e.Instruction.Id)).ToList()));
        }

        return new AtcMergeResult(steps, conflicts, tracked.Count > 0, Signature(plan));
    }

    /// <summary>
    /// Replaces your sequence from its active step onward with the final instruction. Steps already done are not touched.
    /// Refuses when the sequence changed since the comparison was made.
    /// </summary>
    public static bool TryApply(AtcMergeResult result, InstructionSequence plan, out string error)
    {
        if (Signature(plan) != result.PlanSignature)
        {
            error = "Your sequence changed after this comparison. Compare again before applying.";
            return false;
        }
        if (!result.ChangesPlan)
        {
            error = "Your sequence already matches the final instruction.";
            return false;
        }

        // Check every value first so a failure cannot leave the sequence half replaced.
        foreach (var entry in result.Steps.SelectMany(s => s.Entries))
            if (!entry.Instruction.TryNormalize(entry.Target, out _, out error)) return false;

        var first = plan.ActiveIndex;
        for (var i = plan.Count - 1; i > first; i--) plan.RemoveStep(i);
        plan.ClearStep(first);

        for (var k = 0; k < result.Steps.Count; k++)
        {
            var index = k == 0 ? first : plan.AddStep();
            foreach (var entry in result.Steps[k].Entries)
                if (!plan.TrySetEntry(index, entry.Instruction, entry.Target, entry.Linked, out error)) return false;
        }

        error = "";
        return true;
    }

    /// <summary>Everything the sequence sets, as text, to notice when it changed after a comparison.</summary>
    public static string Signature(InstructionSequence plan)
    {
        var text = new StringBuilder();
        text.Append(plan.ActiveIndex).Append('|').Append(plan.Count);
        for (var i = 0; i < plan.Count; i++)
        {
            text.Append('#');
            foreach (var (id, entry) in plan.GetStep(i).Entries.OrderBy(e => e.Key, StringComparer.Ordinal))
                text.Append(id).Append('=').Append(entry.Target.ToString("R", CultureInfo.InvariantCulture)).Append(entry.Linked ? 'L' : 'U').Append(';');
        }
        return text.ToString();
    }

    private static bool Same(Instruction instruction, double a, double b)
    {
        var difference = Math.Abs(a - b);
        // Headings wrap round: 359 and 1 are 2 degrees apart.
        if (instruction is HeadingInstruction) difference = Math.Min(difference % 360, 360 - difference % 360);
        return difference < SameWithin;
    }
}
