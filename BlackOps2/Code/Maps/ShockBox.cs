namespace BlackOps2;

/// <summary>A box for those who are dead for now. Their lightning switches on what hangs on it.</summary>
[Hide]
public sealed class ShockBox : Component, IShop
{
	const string Ready = "maps/zombie_alcatraz/fx_alcatraz_elec_box_amb", Done = "maps/zombie_alcatraz/fx_alcatraz_panel_on_2";
	const float SparkStep = 4;

	internal ShockPlan Plan { get; set; }

	static ZombiesMode Mode => ZombiesMode.Current;
	bool _on, _checked;
	TimeUntil _spark;

	internal bool IsOn => Plan is null || Mode is not { } mode || mode.IsShocked( Plan );
	/// <summary>The middle of the box itself, which hangs on a wall.</summary>
	internal Vector3 Middle => WorldPosition + Vector3.Up * 46;

	IEnumerable<Vector3> IShop.Counters => IsOn || Mode is not { IsMeGhost: true } ? [] : [WorldPosition + Vector3.Up * 40];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => IsOn || !ZombiesMode.IsGhost( player ) ? null : ("shock the box", 0, null);
	void IShop.Buy( PlayerController player ) => Mode?.Zap( player );

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		bool on = IsOn;
		if ( on != _on && _checked && on )
		{
			EffectSystem.Play( Scene, Done, Middle, WorldRotation.Left );
			(Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( "zmb_powerpanel_activate", Middle );
		}
		(_on, _checked) = (on, true);
		if ( on || !_spark || !mode.IsMeGhost ) return;
		_spark = SparkStep;
		EffectSystem.Play( Scene, Ready, Middle, WorldRotation.Left );
	}
}

/// <summary>Loose wires. Whoever touches them is dead for a while.</summary>
[Hide]
public sealed class LooseWires : Component, IShop
{
	const string Sparks = "maps/zombie_alcatraz/fx_alcatraz_sparks_panel_os";

	static ZombiesMode Mode => ZombiesMode.Current;
	TimeUntil _spark;

	IEnumerable<Vector3> IShop.Counters => Mode is { HasAfterlife: true } ? [WorldPosition] : [];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Mode is not { HasAfterlife: true } mode ? null : ("enter Afterlife", 0, mode.LivesOf( player ) > 0 ? null : "You have no Afterlife left");
	void IShop.Buy( PlayerController player )
	{
		if ( Mode is { } mode && mode.LivesOf( player ) > 0 ) ZombiesMode.TouchWires( player );
	}

	protected override void OnUpdate()
	{
		if ( !_spark || Mode is not { HasAfterlife: true } ) return;
		_spark = Game.Random.Float( 2, 6 );
		EffectSystem.Play( Scene, Sparks, WorldPosition, WorldRotation.Forward );
	}
}

/// <summary>What is only in the way of the living. Everyone has their own, so it can be gone for those who died.</summary>
[Hide]
public sealed class Veils : Component
{
	internal GameObject[] Parts { get; set; } = [];
	bool _open;

	protected override void OnUpdate()
	{
		bool open = ZombiesMode.Current is { IsMeGhost: true };
		if ( open == _open ) return;
		_open = open;
		foreach ( var part in Parts ) if ( part.IsValid() ) part.Enabled = !open;
	}
}

/// <summary>The way back from the bridge.</summary>
[Hide]
public sealed class ElectricChair : Component, IShop
{
	internal int Index { get; set; }
	internal Vector3 Counter { get; set; }

	static ZombiesMode Mode => ZombiesMode.Current;

	IEnumerable<Vector3> IShop.Counters => Mode?.IsTaken( Index ) == true ? [] : [Counter];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Mode is null || Mode.IsTaken( Index ) ? null : ("sit down in the electric chair", 0, null);
	void IShop.Buy( PlayerController player ) => ZombiesMode.SitDown( player, Index );
}
