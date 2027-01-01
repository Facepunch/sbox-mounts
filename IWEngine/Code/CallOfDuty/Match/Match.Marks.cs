using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty;

partial class Match
{
	// The game never had these, so the sounds are the closest of its own: a gun's click, and a bullet on a helmet
	const string HitSound = "minefield_click", HeadSound = "bullet_small_metal";
	const float MarkTime = 0.35f, MarkGap = 4, MarkLength = 7, HitPitch = 1.7f, HeadPitch = 1.35f, MarkVolume = 0.6f;
	static readonly Color KillColor = new( 1, 0.25f, 0.2f );

	/// <summary>Whether a cross and a sound tell players that they hit someone.</summary>
	[ConVar( "cod.hitmarkers", ConVarFlags.Saved, Help = "Show and hear when you hit someone" )]
	public static bool HitMarkers { get; set; } = true;

	RealTimeSince _marked = 100, _markSound = 100;
	bool _markKills;

	/// <summary>Tell whoever hurt someone, on the host.</summary>
	static void Mark( GameObject victim, DamageInfo how, bool kills )
	{
		if ( how is null || !victim.IsValid() || PlayerFrom( how.Attacker ) is not { } player || PersonOf( victim ) == player.GameObject ) return;
		// Not for props
		if ( !victim.GetComponentInParent<Sandbox.Npcs.BaseNpc>( true ).IsValid() && !victim.GetComponentInParent<PlayerController>( true ).IsValid() ) return;
		if ( how.Weapon.IsValid() && IsOurs( how.Weapon ) ) ShowMark( player, how.Tags.Contains( GunHit.HeadTag ), kills );
	}

	/// <summary>The same for a vehicle, on the host.</summary>
	internal static void MarkVehicle( DamageInfo how, bool dies )
	{
		if ( PlayerFrom( how.Attacker ) is { } player && how.Weapon.IsValid() && IsOurs( how.Weapon ) ) ShowMark( player, false, dies );
	}

	/// <summary>The whole of someone, even when they sit in something.</summary>
	static GameObject PersonOf( GameObject thing ) => !thing.IsValid() ? null : thing.GetComponentInParent<PlayerController>( true )?.GameObject ?? thing.GetComponentInParent<EnemySoldier>( true )?.GameObject ?? thing.Root;

	static bool IsOurs( GameObject weapon ) => weapon.GetComponent<VehicleGun>( true ).IsValid() || weapon.GetComponent<Barrage>( true ).IsValid() || weapon.GetComponent<Held>( true ).IsValid() || weapon.GetComponent<Grenade>( true ).IsValid() || weapon.GetComponent<GunProjectile>( true ).IsValid();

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

	/// <summary>Tell a player whom they killed, like the game does.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowKilled( PlayerController player, string victim )
	{
		if ( Current is { } match && player.IsValid() && !player.IsProxy ) (match._killed, match._sinceKilled) = (victim, 0);
	}

	/// <summary>Right under the crosshair.</summary>
	void DrawKilled( Painter hud, GameMount mount )
	{
		if ( _sinceKilled < KilledTime ) Write( hud, mount, Words( "CGAME_YOUKILLED", "You killed %s" ).Replace( "%s", _killed ), Screen.Width / 2, 266 * Unit, 14 * Unit, Color.White.WithAlpha( MathF.Min( 1, KilledTime - _sinceKilled ) ), 0.5f );
	}

	void DrawMark( Painter hud )
	{
		if ( !HitMarkers || _marked > MarkTime ) return;
		float unit = Unit, left = 1 - _marked / MarkTime;
		var middle = new Vector2( Screen.Width, Screen.Height ) / 2;
		foreach ( var way in new[] { new Vector2( 1, 1 ), new Vector2( 1, -1 ), new Vector2( -1, 1 ), new Vector2( -1, -1 ) } )
		{
			var (from, to) = (middle + way * MarkGap * unit, middle + way * (MarkGap + MarkLength) * unit);
			hud.Stroke = new Stroke( Color.Black.WithAlpha( 0.5f * left ), 2.6f * unit );
			hud.Line( from, to );
			hud.Stroke = new Stroke( (_markKills ? KillColor : Color.White).WithAlpha( left ), 1.2f * unit );
			hud.Line( from, to );
		}
	}
}
