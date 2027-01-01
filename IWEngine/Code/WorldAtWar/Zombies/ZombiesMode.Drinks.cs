namespace IWEngine.WorldAtWar;

/// <summary>What the Pack-a-Punch is doing.</summary>
public enum PackPhase { Idle, Working, Offering }

/// <summary>The machines that the first map gets, which had none.</summary>
public enum AddedMachines { Off, Perks, PerksAndPack }

// A perk only works once its bottle is empty, and a better gun takes a while
public sealed partial class ZombiesMode
{
	const string KnuckleCrack = "zombie_knuckle_crack";
	/// <summary>Stands for that in the list of what everyone drinks.</summary>
	const int Cracks = -1;
	/// <summary>How long the Pack-a-Punch keeps a gun, and how long it waits for someone to take it.</summary>
	internal const float PackTime = 3.85f, PackOutTime = 0.5f, PackOfferTime = 15;
	const float WaitTalkChance = 0.08f, SipDelay = 0.2f;

	[Title( "Nacht der Untoten Perks" ), Group( "World at War" ), Order( -6 )]
	[ConVar( "waw.nacht_perks", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Put perk machines into Nacht der Untoten, which had none in the original. The Pack-a-Punch can be added as well." )]
	public static AddedMachines NachtPerks { get; set; }

	/// <summary>Whether a machine that the original map doesn't have is there.</summary>
	internal static bool IsAdded( Perk perk ) => NachtPerks == AddedMachines.PerksAndPack || NachtPerks == AddedMachines.Perks && perk != Perk.None;

	/// <summary>What everyone is drinking.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Drinking { get; set; } = new();
	internal PackPhase Pack { get => (PackPhase)SentPack; set => SentPack = (int)value; }
	// Only the engine's own types can be sent to other players
	[Sync( SyncFlags.FromHost )] int SentPack { get; set; }
	[Sync( SyncFlags.FromHost )] internal string PackGun { get; set; } = "";
	[Sync( SyncFlags.FromHost )] Guid PackOwner { get; set; }
	TimeUntil _packWait;

	internal static bool IsDrinking( PlayerController player ) => player.IsValid() && Current is { } mode && mode.Drinking.ContainsKey( IdOf( player ) );

	static string BottleOf( int drink ) => drink == Cracks ? KnuckleCrack : (Perk)drink switch { Perk.Juggernog => "zombie_perk_bottle_jugg", Perk.SpeedCola => "zombie_perk_bottle_sleight", Perk.DoubleTap => "zombie_perk_bottle_doubletap", _ => "zombie_perk_bottle_revive" };
	static (GunKind Kind, float Time) DrinkOf( int drink ) => Mount?.GetGun( BottleOf( drink ) ) is { } bottle && bottle.Clips.TryGetValue( GunAction.Raise, out var clip ) ? (bottle, clip.Length) : default;

	/// <summary>Hand someone a bottle, or let them crack their knuckles. It's over at once in installations without that.</summary>
	void StartDrinking( PlayerController player, int drink )
	{
		var state = HealthOf( player );
		state.Body = player.GameObject;
		if ( DrinkOf( drink ) is not { Kind: not null } what )
		{
			FinishDrink( player, drink );
			return;
		}
		Drinking[IdOf( player )] = drink;
		state.Drunk = what.Time;
		ShowDrink( player, drink );
	}

	void StopDrinking( PlayerController player )
	{
		if ( !Drinking.Remove( IdOf( player ) ) ) return;
		HideDrink( player );
	}

	void TendDrinks()
	{
		foreach ( var (id, drink) in Drinking.ToArray() )
		{
			// Whoever dies in the middle of it gets nothing
			if ( Find( id ) is not { } player || HealthOf( player ) is not { } state || state.Body != player.GameObject )
			{
				Drinking.Remove( id );
				continue;
			}
			if ( !state.Drunk ) continue;
			Drinking.Remove( id );
			FinishDrink( player, drink );
		}
		TendPack();
	}

	void FinishDrink( PlayerController player, int drink )
	{
		// Nobody is left without a gun
		if ( drink == Cracks )
		{
			if ( ClassicRules && IsPlaying && !GunsOf( player ).Any() ) Give( player, StartingGun );
			return;
		}
		Owned[IdOf( player )] = Owned.GetValueOrDefault( IdOf( player ) ) | drink;
		if ( (Perk)drink == Perk.Juggernog && PlayerHealth.Of( player ) is { } health )
		{
			health.SetMost( Perks.JuggernogHealth );
			health.SetNow( Perks.JuggernogHealth );
		}
		TalkAboutPerk( player, (Perk)drink );
	}

	/// <summary>Nobody drinks and no gun is in the machine.</summary>
	void ClearDrinks()
	{
		foreach ( var player in Alive( Scene ) ) StopDrinking( player );
		Drinking.Clear();
		(Pack, PackGun, PackOwner) = (PackPhase.Idle, "", default);
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowDrink( PlayerController player, int drink )
	{
		if ( !player.IsValid() || DrinkOf( drink ) is not { Kind: { } kind } what ) return;
		if ( Current is { } mode && mode.Me == player )
		{
			HandsView.Show( player, kind );
			if ( player.GetComponent<SprintMove>() is { Stance: Stance.Prone } ) mode._crouches = true;
		}
		else if ( drink != Cracks ) HearDrink( player, what.Time );
		if ( drink != Cracks ) player.GetComponent<SurvivorBody>()?.Drink( Mount.FindModel( kind.Weapon.WorldModel ), what.Time );
	}

	/// <summary>What others hear, at the times of the animation they see.</summary>
	static async void HearDrink( PlayerController player, float time )
	{
		foreach ( var (wait, sound) in new[] { (0.53f, "swallow3d"), (0.25f, "bottle_break"), (0.16f, "belch") } )
		{
			await GameTask.DelaySeconds( wait * time );
			if ( !IsDrinking( player ) ) return;
			Mount?.Sounds?.Play( sound, player.GameObject, Vector3.Up * 50 );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void HideDrink( PlayerController player )
	{
		if ( Current is { } mode && mode.Me == player ) HandsView.PutAway();
		if ( player.IsValid() ) player.GetComponent<SurvivorBody>()?.Drink( null, 0 );
	}

	void PlaceHands()
	{
		if ( !Scene.IsEditor ) HandsView.Place( Scene.Camera );
	}

	/// <summary>What the Pack-a-Punch has for someone, or null.</summary>
	(string Title, int Cost, string Problem)? OfferPack( PlayerController player, string problem )
	{
		if ( Pack == PackPhase.Offering ) return IdOf( player ) == PackOwner ? (Mount?.GetGun( PackGun + UpgradedEnd )?.Title ?? "the upgraded gun", 0, null) : null;
		if ( Pack != PackPhase.Idle ) return null;
		if ( problem is null && UpgradeOf( BagOf( player )?.ActiveItem as Gun ) is null ) problem = "This can't be upgraded";
		return (Perks.TitleOf( Perk.None ), Perks.CostOf( Perk.None ), problem);
	}

	/// <summary>Put the gun in someone's hands into the machine, or take it out again.</summary>
	bool UsePack( PlayerController player )
	{
		if ( Pack == PackPhase.Offering )
		{
			if ( IdOf( player ) != PackOwner || IsDown( player ) || Give( player, PackGun + UpgradedEnd ) is null ) return false;
			if ( IsPlaying ) Talk( player, "vox_perk_packa_get", 0.5f );
			(Pack, PackGun) = (PackPhase.Idle, "");
			return true;
		}
		var bag = BagOf( player );
		if ( Pack != PackPhase.Idle || bag?.ActiveItem is not Gun gun || UpgradeOf( gun ) is null ) return false;
		(PackGun, PackOwner, Pack, _packWait) = (gun.GunName, IdOf( player ), PackPhase.Working, PackTime);
		bag.Remove( gun );
		if ( GunsOf( player ).FirstOrDefault( x => x.IsValid() && x != gun ) is { } other ) bag.Switch( other );
		StartDrinking( player, Cracks );
		if ( IsPlaying && Game.Random.Float() < WaitTalkChance ) Talk( player, "vox_perk_packa_wait", 1 );
		return true;
	}

	void TendPack()
	{
		if ( Pack == PackPhase.Idle || !_packWait ) return;
		if ( Pack == PackPhase.Working )
		{
			(Pack, _packWait) = (PackPhase.Offering, PackOutTime + PackOfferTime);
			return;
		}
		// Those who wait too long have lost it
		(Pack, PackGun) = (PackPhase.Idle, "");
		if ( Scene.GetAllComponents<PackMachine>().FirstOrDefault() is { } machine ) AnnounceAt( "packa_deny", machine.WorldPosition + Vector3.Up * 50 );
	}
}
