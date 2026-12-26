namespace BlackOps2;

/// <summary>Something small that hums. Nobody says what it's for.</summary>
[Hide]
public sealed class SongSpot : Component, IShop
{
	const string Hum = "zmb_meteor_loop", Touch = "zmb_meteor_activate";
	const float HearReach = 500, LowReach = 60;

	internal SongPlan Plan { get; set; }
	internal int Index { get; set; }

	static ZombiesMode Mode => ZombiesMode.Current;
	SoundHandle _hum;
	bool _found, _checked;

	internal bool IsFound => Mode is not { } mode || mode.IsOpen( ZombiesMode.NameOf( Plan, Index ) );

	IEnumerable<Vector3> IShop.Counters => Plan is null || IsFound ? [] : [WorldPosition];
	bool IShop.IsSecret => true;
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player )
	{
		if ( Plan is null || IsFound || Mode?.CanTouch( Plan, Index ) != true ) return null;
		// No use for those who still stand
		if ( Plan.IsLow && (player.GetComponent<SoldierMove>() is not { Stance: Stance.Prone } || player.WorldPosition.Distance( WorldPosition ) > LowReach) ) return null;
		return ("touch it", 0, null);
	}
	void IShop.Buy( PlayerController player )
	{
		if ( ((IShop)this).Offer( player ) is not null ) ZombiesMode.TouchSong( player, Plan.Id, Index );
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode || !Scene.Camera.IsValid() ) return;
		var sounds = (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;
		bool found = IsFound;
		if ( found && !_found && _checked ) sounds?.PlayAt( Touch, WorldPosition );
		(_found, _checked) = (found, true);
		bool hums = !found && !Plan.IsLow && mode.IsPlaying && Scene.Camera.WorldPosition.Distance( WorldPosition ) < HearReach;
		if ( hums && !_hum.IsValid() ) _hum = sounds?.Start( Hum, WorldPosition );
		else if ( !hums ) Hush();
	}

	void Hush()
	{
		if ( _hum.IsValid() ) _hum.Stop( 0.5f );
		_hum = null;
	}

	protected override void OnDisabled() => Hush();
}

/// <summary>Shows a digit. The dead can turn it to the next one with a shock.</summary>
[Hide]
public sealed class NumberTube : Component, IShop
{
	internal int Index { get; set; }
	internal GameObject[] Digits { get; set; } = [];
	int _shown = -1;

	static ZombiesMode Mode => ZombiesMode.Current;
	internal Vector3 Middle => WorldPosition;

	IEnumerable<Vector3> IShop.Counters => Mode is { IsMeGhost: true } ? [WorldPosition] : [];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => ZombiesMode.IsGhost( player ) ? ("shock the tube", 0, null) : null;
	void IShop.Buy( PlayerController player ) => Mode?.Zap( player );

	protected override void OnUpdate()
	{
		if ( Mode is not { } mode ) return;
		int digit = mode.DigitOf( Index );
		if ( digit == _shown ) return;
		if ( _shown >= 0 ) (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( "zmb_quest_nixie_count", WorldPosition );
		_shown = digit;
		for ( int i = 0; i < Digits.Length; i++ ) if ( Digits[i].IsValid() ) Digits[i].Enabled = i == digit;
	}
}

/// <summary>Where people can leave points for another time, or get them back.</summary>
[Hide]
public sealed class BankCounter : Component, IShop
{
	internal bool GivesBack { get; set; }

	static ZombiesMode Mode => ZombiesMode.Current;

	IEnumerable<Vector3> IShop.Counters => [WorldPosition];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player )
	{
		if ( Mode is not { IsPlaying: true } mode ) return null;
		int saved = mode.SavingsOf( player );
		return (GivesBack ? $"withdraw {ZombiesMode.BankStep} for a fee of {ZombiesMode.BankFee} [Balance: {saved}]" : $"deposit {ZombiesMode.BankStep} [Balance: {saved}]", 0, mode.CanBank( player, GivesBack ) ? null : $"Bank balance: {saved}");
	}
	void IShop.Buy( PlayerController player ) => ZombiesMode.UseBank( player, GivesBack );
}

/// <summary>Keeps one gun for everyone, also for the next game on this map.</summary>
[Hide]
public sealed class WeaponLocker : Component, IShop
{
	static ZombiesMode Mode => ZombiesMode.Current;

	IEnumerable<Vector3> IShop.Counters => [WorldPosition];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Mode is not { IsPlaying: true } mode ? null : (mode.LockedOf( player ) is { } gun ? $"take the {gun}" : "store your weapon", 0, mode.WhyNoLocker( player ));
	void IShop.Buy( PlayerController player ) => ZombiesMode.UseLocker( player );
}
