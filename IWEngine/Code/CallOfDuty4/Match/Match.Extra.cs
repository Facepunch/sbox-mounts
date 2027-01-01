using Sandbox.Rendering;

namespace IWEngine.CallOfDuty4;

/// <summary>A game type that isn't a part of this mount.</summary>
/// <param name="Title">What it's called.</param>
/// <param name="About">What one does in it, for the lobby.</param>
/// <param name="Goal">The same in a few words, for the menu of a match.</param>
/// <param name="Credit">Those who made it.</param>
sealed record ExtraMode( string Title, string About, string Goal, string Credit );

// Room for one more game type. Its code goes into the folder "Extras", and fills in what it needs of the methods below.
// The compiler leaves out all the others, and without any there are just the two game types of this mount
public sealed partial class Match
{
	/// <summary>Whether this match is of the extra type.</summary>
	[Sync( SyncFlags.FromHost )] public bool IsExtra { get; private set; }

	static ExtraMode Extra
	{
		get
		{
			ExtraMode found = null;
			FindExtra( ref found );
			return found;
		}
	}
	/// <summary>The setting, without what isn't there.</summary>
	static MatchMode PlayedMode => Mode == MatchMode.Extra && Extra is null ? MatchMode.TeamDeathmatch : Mode;
	string GameTitle => IsExtra ? Extra?.Title ?? "" : ModeTitleOf( Played );

	/// <summary>Say what it is, if it can be played.</summary>
	static partial void FindExtra( ref ExtraMode extra );

	// How it goes, on the host

	partial void BeginExtra();
	partial void TendExtra();
	partial void FinishExtra();
	partial void ForgetExtra();
	/// <summary>Someone lost a life.</summary>
	partial void LostExtra( Guid victim );
	/// <summary>Something that isn't a player or a bot of the match is about to be hurt.</summary>
	partial void ScaleExtra( GameObject victim, DamageInfo how, ref float scale );
	partial void HurtExtra( GameObject victim, DamageInfo how );
	/// <summary>Perks besides those of the class.</summary>
	partial void HasExtraPerk( Guid who, string perk, ref bool has );

	// What each player sees of it

	partial void ShowExtra();
	/// <summary>Everything else has moved the camera.</summary>
	partial void ViewExtra();
	partial void DrawExtra( Painter hud, GameMount mount, bool lives );
	/// <summary>Instead of the scores along the upper edge.</summary>
	partial void DrawExtraStanding( Painter hud, GameMount mount );
	partial void SayExtraEnd( ref string text );
	/// <summary>What someone reads who is dead.</summary>
	partial void SayExtraWait( ref string text );
	/// <summary>Instead of the usual options in the lobby.</summary>
	partial void SetExtraOptions( ref LobbyChoice[] choices );

	// A page of its own in the menu

	partial void ReadExtraPage();
	partial void LeaveExtraPage();
	partial void SetExtraPage( ref string title, ref MenuChoice[] choices );

	(string Title, MenuChoice[] Choices) ExtraPage
	{
		get
		{
			var (title, choices) = ("", Array.Empty<MenuChoice>());
			SetExtraPage( ref title, ref choices );
			return (title, choices);
		}
	}

	float ExtraScale( GameObject victim, DamageInfo how )
	{
		float scale = 1;
		ScaleExtra( victim, how, ref scale );
		return scale;
	}

	string EndOfExtra
	{
		get
		{
			var text = "";
			SayExtraEnd( ref text );
			return text;
		}
	}
}
