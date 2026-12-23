namespace BlackOps2;

/// <summary>The people that can be played in the game.</summary>
public enum Soldier
{
	[Title( "My Own Avatar" )] Avatar,
	[Title( "Someone Different for Everyone" )] Random,
	[Title( "Misty" )] Misty,
	[Title( "Marlton" )] Marlton,
	[Title( "Russman" )] Russman,
	[Title( "Stuhlinger" )] Stuhlinger,
	[Title( "Finn (Mob of the Dead)" )] Finn,
	[Title( "Weasel (Mob of the Dead)" )] Weasel,
	[Title( "Billy (Mob of the Dead)" )] Billy,
	[Title( "Sal (Mob of the Dead)" )] Sal,
	[Title( "Dempsey (Origins)" )] Dempsey,
	[Title( "Nikolai (Origins)" )] Nikolai,
	[Title( "Richtofen (Origins)" )] Richtofen,
	[Title( "Takeo (Origins)" )] Takeo,
	[Title( "CDC Team" )] Cdc,
	[Title( "CIA Team" )] Cia,
	[Title( "Prison Guard Team" )] Guard,
	[Title( "Inmate Team" )] Inmate
}

static class Soldiers
{
	static string NameOf( Soldier soldier ) => soldier switch
	{
		Soldier.Misty => "c_zom_player_farmgirl_fb",
		Soldier.Marlton => "c_zom_player_engineer_fb",
		Soldier.Russman => "c_zom_player_oldman_fb",
		Soldier.Stuhlinger => "c_zom_player_reporter_fb",
		Soldier.Finn => "c_zom_player_oleary_fb",
		Soldier.Weasel => "c_zom_player_arlington_fb",
		Soldier.Billy => "c_zom_player_handsome_fb",
		Soldier.Sal => "c_zom_player_deluca_fb",
		Soldier.Dempsey => "c_zom_tomb_dempsey_fb",
		Soldier.Nikolai => "c_zom_tomb_nikolai_fb",
		Soldier.Richtofen => "c_zom_tomb_richtofen_fb",
		Soldier.Takeo => "c_zom_tomb_takeo_fb",
		Soldier.Cdc => "c_zom_player_cdc_fb",
		Soldier.Cia => "c_zom_player_cia_fb",
		Soldier.Guard => "c_zom_player_grief_guard_fb",
		Soldier.Inmate => "c_zom_player_grief_inmate_fb",
		_ => null
	};

	/// <summary>Where their model is, or null for those that this installation doesn't have.</summary>
	public static string ModelOf( GameMount mount, Soldier soldier ) => mount.FindModel( NameOf( soldier ) );

	/// <summary>Who a player is, by their own wish first and the server's choice otherwise.</summary>
	public static Soldier Of( GameMount mount, PlayerController player, string wish )
	{
		if ( !MovementSystem.IsOn ) return Soldier.Avatar;
		var owner = player.Network.Owner;
		var chosen = Enum.TryParse( wish, true, out Soldier own ) && Enum.IsDefined( own ) ? own : MovementSystem.Character;
		if ( chosen != Soldier.Random ) return chosen;
		var all = Enum.GetValues<Soldier>().Where( x => ModelOf( mount, x ) is not null ).ToArray();
		return all.Length == 0 ? Soldier.Avatar : all[(int)((owner?.SteamId.ValueUnsigned ?? 0) % (ulong)all.Length)];
	}
}
