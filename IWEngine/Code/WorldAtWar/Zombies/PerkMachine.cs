namespace IWEngine.WorldAtWar;

/// <summary>Sells a perk, or a better gun for the one in your hands.</summary>
[Hide]
public sealed class PerkMachine : Component, IShop
{
	internal MachinePlan Plan { get; set; }
	internal GameObject Body { get; set; }
	/// <summary>How it looks with power.</summary>
	internal Model Lit { get; set; }

	/// <summary>The part of the Pack-a-Punch that moves, or null.</summary>
	internal PackMachine Pack { get; set; }

	Model _dark;
	bool _lit;

	static ZombiesMode Mode => ZombiesMode.Current;

	string IShop.Id => Plan?.Id;
	IEnumerable<Vector3> IShop.Counters => Plan is null || !IsThere ? [] : [Plan.Counter];
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Mode?.OfferPerk( player, Plan.Perk );

	bool IShop.Sell( PlayerController player )
	{
		if ( Mode?.SellPerk( player, Plan.Perk ) != true ) return false;
		// Those who take their gun out have paid already
		if ( Plan.Perk == Perk.None && Mode.Pack == PackPhase.Idle ) return true;
		Hear( Perks.StingOf( Plan.Perk ) );
		Hear( Plan.Perk == Perk.None ? "bottle_dispense3d" : "bottle_dispense" );
		return true;
	}

	/// <summary>Machines that the original map doesn't have are only there when the host wants them.</summary>
	bool IsThere => !Plan.Added || ZombiesMode.IsAdded( Plan.Perk );

	void Hear( string sound ) => ZombiesMode.AnnounceAt( sound, WorldPosition + Vector3.Up * 50 );

	protected override void OnUpdate()
	{
		if ( Mode is not { } mode || !Body.IsValid() || !Lit.IsValid() || Body.GetComponent<ModelRenderer>( true ) is not { } look ) return;
		_dark ??= look.Model;
		if ( Body.Enabled != IsThere ) Body.Enabled = IsThere;
		if ( Pack.IsValid() && Pack.Enabled != IsThere )
		{
			Pack.Enabled = IsThere;
			if ( Pack.Flag.IsValid() ) Pack.Flag.Enabled = IsThere;
		}
		bool lit = mode.HasPowerFor( Plan.Perk ) && IsThere;
		if ( lit ) Sing();
		if ( lit == _lit ) return;
		_lit = lit;
		look.Model = lit ? Lit : _dark;
		_hum?.Stop( 0.5f );
		_hum = lit && !Pack.IsValid() ? Sounds?.Play( "perks_machine_loop", Body, Vector3.Up * 50 ) : null;
		_nextSong = Game.Random.Float( ShortestWait, LongestWait );
	}

	const float ShortestWait = 31, LongestWait = 45, SongChance = 0.15f;
	SoundHandle _hum;
	TimeUntil _nextSong;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	/// <summary>Machines with power sing now and then, which the host decides.</summary>
	void Sing()
	{
		if ( !Networking.IsHost || !_lit || !_nextSong ) return;
		_nextSong = Game.Random.Float( ShortestWait, LongestWait );
		if ( Game.Random.Float() >= SongChance ) return;
		Hear( "electrical_surge" );
		Hear( Perks.JingleOf( Plan.Perk ) );
	}

	protected override void OnDestroy() => _hum?.Stop();
}
