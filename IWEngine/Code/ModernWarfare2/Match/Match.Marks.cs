using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

partial class Match
{
	const string HitSound = "MP_hit_alert", HeadSound = "bullet_impact_headshot_2";
	const float MarkTime = 1, MarkSize = 24, HitPitch = 1, HeadPitch = 1, MarkVolume = 0.6f;
	static readonly Color KillColor = new( 1, 0.25f, 0.2f );

	/// <summary>Whether a cross and a sound tell players that they hit someone.</summary>
	[ConVar( "mw2.hitmarkers", ConVarFlags.Saved, Help = "Show and hear when you hit someone" )]
	public static bool HitMarkers { get; set; } = true;

	RealTimeSince _marked = 100, _markSound = 100;
	bool _markKills;

	/// <summary>Tell whoever hurt someone, on the host.</summary>
	static void Mark( GameObject victim, DamageInfo how, bool kills )
	{
		if ( how is null || !victim.IsValid() || PlayerFrom( how.Attacker ) is not { } player || victim.Root == player.GameObject.Root ) return;
		// Not for props
		if ( !victim.GetComponentInParent<Sandbox.Npcs.BaseNpc>( true ).IsValid() && !victim.GetComponentInParent<PlayerController>( true ).IsValid() ) return;
		if ( how.Weapon.IsValid() && IsOurs( how.Weapon ) ) ShowMark( player, how.Tags.Contains( GunHit.HeadTag ), kills );
	}

	static bool IsOurs( GameObject weapon ) => weapon.GetComponent<Held>( true ).IsValid() || weapon.GetComponent<Grenade>( true ).IsValid() || weapon.GetComponent<GunProjectile>( true ).IsValid() || weapon.GetComponent<Charge>( true ).IsValid() || weapon.GetComponent<SupportFire>( true ).IsValid();

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowMark( PlayerController player, bool head, bool kills )
	{
		if ( !HitMarkers || Current is not { } match || !player.IsValid() || player.IsProxy ) return;
		match._markKills = kills || (match._markKills && match._marked < 0.05f);
		match._marked = 0;
		// A blast can hit many at once
		if ( match._markSound < 0.03f && !head ) return;
		match._markSound = 0;
		if ( Mount?.Sounds?.PlayFlat( head ? HeadSound : HitSound ) is not { } sound ) return;
		sound.Pitch = head ? HeadPitch : HitPitch;
		sound.Volume = MarkVolume;
	}

	const float PointsTime = 1.8f;
	RealTimeSince _sincePoints = 100;
	int _points;

	/// <summary>Tell a player what a kill was worth.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowKilled( PlayerController player, string victim, int points )
	{
		if ( Current is not { } match || !player.IsValid() || player.IsProxy || points <= 0 ) return;
		// Several at once add up
		match._points = match._sincePoints < 0.8f ? match._points + points : points;
		match._sincePoints = 0;
		match._deathsInRow = 0;
	}

	/// <summary>Right above the crosshair, large at first.</summary>
	void DrawPoints( Painter hud, GameMount mount )
	{
		if ( _sincePoints > PointsTime || Hardcore ) return;
		float seen = MathF.Min( 1, (PointsTime - _sincePoints) * 2 ), size = MathX.Lerp( 30, 20, MathF.Min( 1, _sincePoints * 8 ) );
		WriteBig( hud, mount, $"+{_points}", Screen.Width / 2 + 20 * Unit, 205 * Unit, size * Unit, new Color( 1, 1, 0.5f, seen ), 0.5f );
	}

	void DrawMark( Painter hud )
	{
		if ( !HitMarkers || _marked > MarkTime ) return;
		float half = MarkSize / 2 * Unit;
		var middle = Screen.Size / 2;
		Picture( hud, "damage_feedback", new Rect( middle.x - half, middle.y - half, half * 2, half * 4 ), (_markKills ? KillColor : Color.White).WithAlpha( 1 - _marked / MarkTime ) );
	}
}
