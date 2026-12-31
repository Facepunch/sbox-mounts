using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty;

// Battle ranks, which United Offensive gives to those who score, and what they bring
public sealed partial class Match
{
	const int PointsForRank = 10, MostRank = 4, GlassesRank = 2, StrikeRank = 4;
	const float FirstStrikeWait = 45, StrikeWait = 120, StrikeLuck = 15, RankTime = 5;

	// By rank, from the game's own script
	static int[] GunClips => [4, 4, 5, 5, 6];
	static int[] PistolClips => [2, 3, 3, 4, 4];
	static int[] Grenades => [1, 2, 2, 2, 3];
	static int[] Smokes => [1, 1, 2, 2, 2];
	static int[] Satchels => [0, 0, 0, 1, 1];

	int RankOf( Guid id ) => Math.Clamp( Scores.GetValueOrDefault( id ) / PointsForRank, 0, MostRank );

	/// <summary>How many grenades someone has with a gun.</summary>
	internal static int GrenadesOf( Guid id, string gun ) => Expansion.IsOn && Current is { } match && IsRunning ? Grenades[match.RankOf( id )] : GunKind.GrenadesWith( gun );

	/// <summary>Hand out what someone of a rank gets on top of the usual, and as much ammunition as that rank has.</summary>
	Held[] ArmByRank( PlayerController player, Entry entry, int rank, Held thrown, Held pistol, Held gun )
	{
		SetSpare( player, thrown, Grenades[rank] );
		SetSpare( player, pistol, pistol?.Kind is { } side ? side.Weapon.ClipSize * PistolClips[rank] : 0 );
		SetSpare( player, gun, gun?.Kind is { } main ? main.Weapon.ClipSize * (GunClips[rank] + (main.Weapon.BoltAction ? 2 : main.Weapon.SemiAuto ? 1 : 0)) : 0 );
		var smoke = Give( player, "smokegrenade_mp", SmokeSlot );
		SetSpare( player, smoke, Smokes[rank] );
		var satchel = Satchels[rank] > 0 ? Give( player, "satchelcharge_mp", SatchelSlot ) : null;
		SetSpare( player, satchel, Satchels[rank] );
		var glasses = rank < GlassesRank ? null : Give( player, rank >= StrikeRank ? "binoculars_artillery_mp" : "binoculars_mp", GlassesSlot );
		if ( glasses is Gun { Kind.Strikes: true } caller )
		{
			entry.NextStrike ??= FirstStrikeWait;
			caller.StrikeReady = entry.NextStrike.Value;
		}
		return [smoke, satchel, glasses];
	}

	static void SetSpare( PlayerController player, Held item, int count )
	{
		if ( item is { PrimaryAmmoType: { } ammo } ) BagOf( player )?.SetAmmo( ammo, count );
	}

	/// <summary>How long someone has to wait for artillery after this time, or null outside of matches.</summary>
	internal static float? NextStrike( PlayerController player )
	{
		if ( Current is not { Phase: MatchPhase.Play } match || !match._entries.TryGetValue( IdOf( player ), out var entry ) ) return null;
		float wait = StrikeWait + Game.Random.Float( StrikeLuck );
		entry.NextStrike = wait;
		return wait;
	}

	/// <summary>How the sounds of someone's radio begin.</summary>
	internal static string VoiceOf( PlayerController player ) => (Current is { } match && player.IsValid() ? IsRunning ? match.NationOf( IdOf( player ) ) : SoldierSystem.Of( player )?.Nation : null) switch { "british" => "uk", "russian" => "ru", "german" => "ge", _ => "us" };

	/// <summary>Whether this player hears someone's radio: their own, or that of friends who are close.</summary>
	internal static bool Hears( PlayerController caller, float reach )
	{
		if ( Current is not { Me: { } me } match || !caller.IsValid() ) return false;
		return me == caller || match.IsTeams && match.TeamOf( IdOf( caller ) ) == match.TeamOf( MyId ) && me.WorldPosition.Distance( caller.WorldPosition ) < reach;
	}

	/// <summary>Walk over grenades to take them along, unless there are enough of them already.</summary>
	static bool TakeThrown( PlayerController player, GunKind kind )
	{
		if ( BagOf( player ) is not { } bag ) return false;
		int slot = kind.Weapon["weaponSlot"] switch { "smokegrenade" => SmokeSlot, "satchel" => SatchelSlot, _ => GrenadeSlot };
		if ( bag.Items.OfType<Held>().FirstOrDefault( x => x.Slot == slot ) is { } own )
		{
			if ( own.GunName != kind.Id || own.PrimaryAmmoType is not { } ammo || bag.GetAmmo( ammo ) >= kind.Weapon.MaxAmmo ) return false;
			bag.SetAmmo( ammo, bag.GetAmmo( ammo ) + 1 );
			return true;
		}
		if ( Give( player, kind.Id, slot ) is not { } item ) return false;
		SetSpare( player, item, 1 );
		return true;
	}

	// What this player sees of it

	int _rank;
	RealTimeSince _sinceRank = 100;
	bool _rose;

	/// <summary>Let this player know when they rise, or fall.</summary>
	void TendRank()
	{
		int rank = Phase == MatchPhase.Play && Expansion.IsOn ? RankOf( MyId ) : 0;
		if ( rank == _rank ) return;
		_rose = rank > _rank;
		_rank = rank;
		if ( Phase != MatchPhase.Play || !Expansion.IsOn ) return;
		_sinceRank = 0;
		Mount?.Sounds?.PlayFlat( _rose ? "mp_promotion" : "mp_demotion" );
	}

	void DrawRank( Painter hud, GameMount mount, PlayerController me )
	{
		if ( !Expansion.IsOn ) return;
		float unit = Unit;
		Picture( hud, $"gfx/hud/hud@us_rank{_rank + 1}.dds", new Rect( 119 * unit, 405 * unit, 24 * unit, 24 * unit ), Color.White.WithAlpha( 0.7f ) );
		if ( BagOf( me )?.Items.OfType<Gun>().FirstOrDefault( x => x.Kind is { Strikes: true } ) is { StrikeReady: var ready } && ready ) Picture( hud, "gfx/hud/hud@fire_ready_shell.dds", new Rect( 146 * unit, 440 * unit, 28 * unit, 28 * unit ), Color.White );
		if ( SoldierMove.Of( me ) is { Breath: < 1 } move )
		{
			Shade( hud, new Rect( 100 * unit, 474 * unit, 40 * unit, 3 * unit ), Color.Black.WithAlpha( 0.5f ) );
			Shade( hud, new Rect( 100 * unit, 474 * unit, 40 * unit * move.Breath, 3 * unit ), Color.Lerp( new( 0.8f, 0.2f, 0.1f ), new( 0.8f, 0.8f, 0.7f ), move.Breath ) );
		}
		if ( _sinceRank > RankTime || !_rose || _rank == 0 ) return;
		float seen = Math.Clamp( RankTime - _sinceRank, 0, 1 );
		Write( hud, mount, Words( "GMI_RANK_PROMOTION", "You have been promoted!" ), Screen.Width / 2, 110 * unit, 20 * unit, Gold.WithAlpha( seen ), 0.5f );
		Write( hud, mount, Words( $"GMI_RANK_{_rank + 1}_MESSAGE" ), Screen.Width / 2, 130 * unit, 13 * unit, Color.White.WithAlpha( seen ), 0.5f );
	}
}
