namespace BlackOps2;

// A perk only works once its bottle is empty
public sealed partial class ZombiesMode
{
	/// <summary>What everyone is drinking.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Drinking { get; set; } = new();

	const float BurpDelay = 0.5f;

	internal static bool IsDrinking( PlayerController player ) => player.IsValid() && Current is { } mode && mode.Drinking.ContainsKey( IdOf( player ) );

	internal static string BottleOf( Perk perk ) => perk switch
	{
		Perk.Juggernog => "zombie_perk_bottle_jugg",
		Perk.DoubleTap => "zombie_perk_bottle_doubletap",
		Perk.SpeedCola => "zombie_perk_bottle_sleight",
		Perk.StaminUp => "zombie_perk_bottle_marathon",
		Perk.MuleKick => "zombie_perk_bottle_additionalprimaryweapon",
		Perk.Deadshot => "zombie_perk_bottle_deadshot",
		Perk.Flopper => "zombie_perk_bottle_nuke",
		Perk.Tombstone => "zombie_perk_bottle_tombstone",
		Perk.WhosWho => "zombie_perk_bottle_whoswho",
		Perk.Cherry => "zombie_perk_bottle_cherry",
		Perk.Vulture => "zombie_perk_bottle_vulture",
		_ => "zombie_perk_bottle_revive"
	};

	static (GunKind Bottle, float Time) DrinkOf( Perk perk ) => Mount?.GetBlade( BottleOf( perk ) ) is { } bottle && bottle.Clips.TryGetValue( GunAction.Raise, out var clip ) ? (bottle, clip.Length) : default;

	/// <summary>Hand someone a bottle. Without one they get the perk at once.</summary>
	void StartDrinking( PlayerController player, Perk perk )
	{
		var state = HealthOf( player );
		state.Body = player.GameObject;
		if ( DrinkOf( perk ) is not { Bottle: not null } drink )
		{
			GivePerk( player, perk );
			return;
		}
		Drinking[IdOf( player )] = (int)perk;
		state.Drunk = drink.Time;
		ShowDrink( player, (int)perk );
	}

	void StopDrinking( Guid id, Health state )
	{
		if ( Drinking.Remove( id ) ) state.Drunk = 0;
	}

	void TendDrinks()
	{
		foreach ( var (id, perk) in Drinking.ToArray() )
		{
			// Whoever dies in the middle of it gets nothing
			if ( Find( id ) is not { } player || HealthOf( player ) is not { } state || state.Body != player.GameObject )
			{
				Drinking.Remove( id );
				continue;
			}
			if ( !state.Drunk ) continue;
			Drinking.Remove( id );
			GivePerk( player, (Perk)perk );
			ShowBurp( player );
		}
	}

	void GivePerk( PlayerController player, Perk perk )
	{
		Owned[IdOf( player )] = Owned.GetValueOrDefault( IdOf( player ) ) | (int)perk;
		if ( perk != Perk.Juggernog || PlayerHealth.Of( player ) is not { } health ) return;
		health.SetMost( Perks.JuggernogHealth );
		health.SetNow( Perks.JuggernogHealth );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowDrink( PlayerController player, int perk )
	{
		if ( !player.IsValid() || DrinkOf( (Perk)perk ) is not { Bottle: { } bottle } drink ) return;
		if ( Current?.Me == player ) HandsView.Show( player, bottle, GunAction.Raise );
		player.GetComponent<SoldierBody>()?.Drink( Mount.FindModel( bottle.Weapon.WorldModel ), drink.Time );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static async void ShowBurp( PlayerController player )
	{
		await GameTask.DelaySeconds( BurpDelay );
		if ( player.IsValid() ) SayAs( player, "exert_burp" );
	}

	/// <summary>Let a player say something in the voice of who they are. Those without one of their own borrow it.</summary>
	static void SayAs( PlayerController player, string what )
	{
		if ( Mount is not { Sounds: { } sounds } ) return;
		int voice = player.GetComponent<SoldierBody>()?.Who switch { Soldier.Russman => 0, Soldier.Stuhlinger => 1, Soldier.Misty => 2, _ => 3 };
		var lines = sounds.Find( $"vox_plr_{voice}_{what}_" );
		if ( lines.Length > 0 ) sounds.Play( Game.Random.FromArray( lines ), player.GameObject, Vector3.Up * 50 );
	}
}
