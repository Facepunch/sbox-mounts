using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

partial class Match
{
	const string HitSound = "MP_hit_alert", HeadSound = "bullet_impact_headshot_2";
	const float MarkTime = 1, MarkSize = 24, HitPitch = 1, HeadPitch = 1, MarkVolume = 0.6f;
	static readonly Color KillColor = new( 1, 0.25f, 0.2f );

	/// <summary>Whether a cross and a sound tell players that they hit someone.</summary>
	[ConVar( "cod4.hitmarkers", ConVarFlags.Saved, Help = "Show and hear when you hit someone" )]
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

	const float KilledTime = 3;
	RealTimeSince _sinceKilled = KilledTime;
	string _killed;
	int _points;

	/// <summary>Tell a player whom they killed, like the game does.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowKilled( PlayerController player, string victim, int points )
	{
		if ( Current is { } match && player.IsValid() && !player.IsProxy ) (match._killed, match._points, match._sinceKilled) = (victim, points, 0);
	}

	/// <summary>Right under the crosshair.</summary>
	void DrawKilled( Painter hud, GameMount mount )
	{
		if ( _sinceKilled > KilledTime ) return;
		float seen = MathF.Min( 1, KilledTime - _sinceKilled );
		if ( _points > 0 ) Write( hud, mount, $"+{_points}", Screen.Width / 2, 205 * Unit, 22 * Unit, Gold.WithAlpha( seen ), 0.5f );
		Write( hud, mount, $"You killed {_killed}", Screen.Width / 2, 290 * Unit, 14 * Unit, Color.White.WithAlpha( seen ), 0.5f );
	}

	void DrawMark( Painter hud )
	{
		if ( !HitMarkers || _marked > MarkTime ) return;
		float half = MarkSize / 2 * Unit;
		var middle = Screen.Size / 2;
		Picture( hud, "damage_feedback", new Rect( middle.x - half, middle.y - half, half * 2, half * 4 ), (_markKills ? KillColor : Color.White).WithAlpha( 1 - _marked / MarkTime ) );
	}
}
