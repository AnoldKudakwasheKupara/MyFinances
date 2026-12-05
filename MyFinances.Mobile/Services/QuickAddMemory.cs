using System.Text.Json;
using MyFinances.Entities;

namespace MyFinances.Mobile.Services;

/// <summary>An entry saved from quick add, kept for "Repeat last".</summary>
public sealed record QuickAddEntry(
	TransactionType Type,
	decimal Amount,
	int AccountId,
	int? CategoryId,
	int? ToAccountId,
	decimal? ToAmount,
	string? Description,
	string? Counterparty = null,
	string? Spender = null,
	int? ProjectId = null,
	TransactionIntent? Intent = null);

/// <summary>
/// What quick add remembers on this phone, so the next entry takes
/// fewer taps: the categories used most and lately (they go first),
/// the last account, and the last entry for "Repeat last". Kept for
/// the person signed in only; someone else signing in starts afresh.
/// </summary>
public static class QuickAddMemory
{
	private const string Key = "quick_add_memory";

	/// <summary>How much an older use still counts each time another is made.</summary>
	private const double Fade = 0.9;

	private const int MaxCategories = 60;

	private sealed class Stored
	{
		public int? PersonId { get; set; }

		public Dictionary<int, double> Scores { get; set; } = [];

		public int? LastAccountId { get; set; }

		public QuickAddEntry? Last { get; set; }

		/// <summary>The planned / unplanned / impulse tag last chosen for each category, for those that have one.</summary>
		public Dictionary<int, TransactionIntent> Intents { get; set; } = [];
	}

	/// <summary>The tag last used with this category, if one ever was; nothing otherwise.</summary>
	public static TransactionIntent? IntentFor(int? personId, int? categoryId) =>
		categoryId is { } id && Load(personId).Intents.TryGetValue(id, out var intent) ? intent : null;

	/// <summary>The last entry saved from quick add by this person, if any.</summary>
	public static QuickAddEntry? Last(int? personId) => Load(personId).Last;

	/// <summary>The account used last, if any.</summary>
	public static int? LastAccountId(int? personId) => Load(personId).LastAccountId;

	/// <summary>How often and how lately a category was used: higher goes first.</summary>
	public static Func<int, double> Scores(int? personId)
	{
		var scores = Load(personId).Scores;
		return id => scores.TryGetValue(id, out var score) ? score : 0;
	}

	public static void Remember(int? personId, QuickAddEntry entry)
	{
		var stored = Load(personId);
		stored.PersonId = personId;
		stored.Last = entry;
		stored.LastAccountId = entry.AccountId;

		if (entry.CategoryId is { } category)
		{
			foreach (var id in stored.Scores.Keys.ToList())
				stored.Scores[id] *= Fade;

			stored.Scores[category] = stored.Scores.GetValueOrDefault(category) + 1;

			stored.Scores = stored.Scores
				.Where(s => s.Value >= 0.05)
				.OrderByDescending(s => s.Value)
				.Take(MaxCategories)
				.ToDictionary(s => s.Key, s => s.Value);

			if (entry.Intent is { } intent and not TransactionIntent.None)
				stored.Intents[category] = intent;
		}

		Preferences.Set(Key, JsonSerializer.Serialize(stored));
	}

	/// <summary>On sign-out: nothing of this person stays on the phone.</summary>
	public static void Forget() => Preferences.Remove(Key);

	private static Stored Load(int? personId)
	{
		try
		{
			var json = Preferences.Get(Key, null);
			var stored = json == null ? null : JsonSerializer.Deserialize<Stored>(json);

			return stored != null && stored.PersonId == personId ? stored : new Stored { PersonId = personId };
		}
		catch (JsonException)
		{
			return new Stored { PersonId = personId };
		}
	}
}
