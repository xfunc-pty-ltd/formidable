using System.Reflection;
using Formidable.Blazor.Tests.Fixtures;
using Microsoft.AspNetCore.Components.Forms;

namespace Formidable.Blazor.Tests;

/// <summary>
/// A census of every record the engine keeps by field, with what
/// <see cref="IFormidableEngine.Forget"/> does to each. The engine has no single per-field record
/// to drop, so the call removes a field from each collection by hand, and a collection added
/// later is one the call does not know of until somebody decides.
/// </summary>
public class ForgetRecordCensusTests
{
    private const string Removed = "removed: the call takes the field out";
    private const string Joined = "joined: the call adds the field, as an edit does";

    // The fields are private, so they are named by string. A rename, a removal or a new record
    // makes the lists differ and fails the test, which is the point: the row is re-read with the
    // declaration beside it.
    private static readonly Dictionary<string, string> Decisions = new()
    {
        ["FormidableEngine._touched"] = Removed,
        ["FormidableEngine._engagedFields"] = Removed,
        ["FormidableEngine._liveVerdicts"] = Removed,
        ["FormidableEngine._revealedErrorFields"] = Removed,
        ["FormidableEngine._revealedAdvisoryFields"] = Removed,
        ["FormidableEngine._serverErrors"] = Removed,
        ["FormidableEngine._serverAdvisories"] = Removed,
        ["FormidableEngine._heldBackFields"] = Removed,
        ["FormidableEngine._submitVerdictErrors"] = Removed,
        ["FormidableEngine._submitVerdictAdvisories"] = Removed,

        ["FormidableEngine._pendingDebouncedLiveFields"] = Joined,
        ["FormidableEngine._pendingRefreshFields"] = Joined,
        ["SubmitCoverageTracker._editedPastHold"] = Joined,

        ["FormidableEngine._returnedRefreshFields"] = "kept: fields a cancelled re-check left waiting, which the next check takes into its scope",
        ["FormidableEngine._validatingScope"] = "kept: the published copy of the running pass's scope, which lights the checking indicator",
        ["FormidableEngine._currentPassScope"] = "kept: the running pass's scope, copied into the record a displaced check is given back from; the call's own check takes the forgotten fields as its scope",
        ["DisplacedChecks.<LiveFields>k__BackingField"] = "kept: a check the field is still owed",
        ["DisplacedChecks.<StoodDownFields>k__BackingField"] = "joined while a submit or load runs, as an edit's field is; otherwise kept",
        ["DisplacedChecks.<RecheckFields>k__BackingField"] = "kept: the re-check a submit or load cancelled, restarted with these fields if that pass ends unanswered",
#if NET11_0_OR_GREATER
        ["FormidableEngine._blazorPendingFields"] = "kept: the last reading of the fields Blazor's own checks hold pending",
        ["FormidableEngine._blazorFaultedFields"] = "kept: the last reading of the fields Blazor's own checks faulted on",
#endif
        ["SubmitCoverageTracker._coverageErrorFields"] = "kept: error fields of an answer already computed; the call's edit note keeps a held answer from vouching for the field",
        ["SubmitCoverageTracker._heldCoverageErrorFields"] = "kept: error fields of an answer already computed; the call's edit note keeps a held answer from vouching for the field",
        ["SubmitCoverageTracker._lastSubmitAnswerErrorFields"] = "kept: error fields of an answer already computed; the call's edit note keeps a held answer from vouching for the field",

        ["FormidableEngine._publishedViews"] = "not an answer: what the last publish showed, for the next one's diff",
        ["FormidableEngine._publishedOrder"] = "not an answer: the order the last publish listed by",
        ["FormidableEngine._fieldOrder"] = "not an answer: the order the page resolved",
        ["FormidableEngine._requirements"] = "not an answer: what the rules require, a fact of the model",
    };

    // Property: every collection the engine, its coverage tracker and its record of displaced
    // checks keep by field has a row above saying what a Forget call does with it, and every row
    // names a collection that exists. Mutation that must break it: remove one row (or add a
    // collection of FieldIdentifier to the engine), and the test names the record with no
    // decision.
    [Fact]
    public void Every_record_kept_by_field_has_a_decision_for_Forget()
    {
        var records = new[] { typeof(FormidableEngine<EngineOrder>), typeof(SubmitCoverageTracker), typeof(DisplacedChecks) }
            .SelectMany(type => type
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(field => HoldsFields(field.FieldType))
                .Select(field => $"{NameOf(type)}.{field.Name}"))
            .ToHashSet(StringComparer.Ordinal);

        var undecided = records.Except(Decisions.Keys).Order(StringComparer.Ordinal).ToArray();
        var gone = Decisions.Keys.Except(records).Order(StringComparer.Ordinal).ToArray();

        Assert.True(
            undecided.Length == 0,
            "A record kept by field has no decision for Forget: " + string.Join(", ", undecided)
            + ". Decide what a Forget call does with it (remove the field in FormidableEngine.ForgetAnswers,"
            + " add it as an edit does, or leave it and say why), then add its row to Decisions.");
        Assert.True(
            gone.Length == 0,
            "Decisions names a record the engine no longer has: " + string.Join(", ", gone)
            + ". Rename or remove the row, and read the decision again against the declaration.");
        Assert.All(Decisions.Values, decision => Assert.False(string.IsNullOrWhiteSpace(decision)));
    }

    private static string NameOf(Type type) => type.IsGenericType ? type.Name[..type.Name.IndexOf('`')] : type.Name;

    /// <summary>Whether a field of this type is a collection keyed by or holding <see cref="FieldIdentifier"/>: a delegate that only mentions the type is not one.</summary>
    private static bool HoldsFields(Type type)
    {
        if (typeof(Delegate).IsAssignableFrom(type))
        {
            return false;
        }

        if (type.IsArray)
        {
            return HoldsFields(type.GetElementType()!);
        }

        return type == typeof(FieldIdentifier)
            || (type.IsGenericType && type.GetGenericArguments().Any(HoldsFields));
    }
}
