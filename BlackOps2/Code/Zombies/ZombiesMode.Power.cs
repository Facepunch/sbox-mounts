namespace BlackOps2;

// Perk machines, the Pack-a-Punch and one door go by the power
public sealed partial class ZombiesMode
{
	internal const string NeedsPower = "You must turn on the power first";
	/// <summary>What a generator costs for each player, how long one person has to guard it, and how close they have to stay.</summary>
	const int GeneratorCost = 200;
	const float GeneratorTime = 40, GeneratorFade = 20, GeneratorReach = 260, GeneratorHeight = 130;
	/// <summary>Machines further away than this don't belong to any generator.</summary>
	const float GeneratorRange = 1500;
	const float ChargeStep = 0.2f, FirstCharge = 0.02f;

	/// <summary>How far along everything is that gives power. It's on at 1.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, float> Charges { get; set; } = new();
	TimeUntil _nextCharge;

	internal float ChargeOf( string id ) => Charges.GetValueOrDefault( id );
	internal bool IsOn( string id ) => ChargeOf( id ) >= 1;
	internal int CostOf( PowerPlan power ) => power.IsGenerator && Phase != RoundPhase.Off ? GeneratorCost * Math.Max( 1, Alive( Scene ).Count() ) : 0;

	internal string WhyNot( PlayerController player, PowerPlan power ) =>
		Phase == RoundPhase.Over ? "The game is over" : Points.GetValueOrDefault( IdOf( player ) ) < CostOf( power ) ? "Not enough points" : null;

	/// <summary>Whether a machine works. Without rounds everything does.</summary>
	internal bool HasPower( MachineKind kind, Vector3 at )
	{
		if ( BoxOf( kind ) is { } box && !IsShocked( box ) ) return false;
		if ( Phase == RoundPhase.Off || kind.Hangs || Map?.Layout is not { Switches: { Length: > 0 } switches } ) return true;
		if ( !switches[0].IsGenerator )
			// Those who play alone can have this one right away
			return kind.Surprises || kind.Perk == Perk.QuickRevive && IsSolo || IsOn( switches[0].Id );
		if ( kind.Upgrades ) return switches.All( x => IsOn( x.Id ) );
		var near = switches.MinBy( x => x.Middle.Distance( at ) );
		return near.Middle.Distance( at ) > GeneratorRange || IsOn( near.Id );
	}

	string PowerProblem( MachineKind kind, Vector3 at ) => BoxOf( kind ) is not null ? "This machine needs a shock from Afterlife" : Map?.Layout.Switches is not [{ IsGenerator: true }, ..] switches ? NeedsPower : kind.Upgrades ? "You must start all six generators first" : $"You must start {switches.MinBy( x => x.Middle.Distance( at ) ).Title} first";

	[Rpc.Host]
	internal static void TurnOn( PlayerController player, string id )
	{
		if ( Current is not { } mode || !player.IsValid() || Rpc.Caller is { } caller && player.Network.Owner is { } owner && owner != caller ) return;
		if ( mode.Map?.Layout.Switches.FirstOrDefault( x => x.Id == id ) is not { } power || mode.ChargeOf( id ) > 0 || !power.IsGenerator && !mode.IsThere( BuildKind.PowerSwitch ) || IsDown( player ) || mode.WhyNot( player, power ) is not null || power.Counter.Distance( player.WorldPosition ) > DoorReach ) return;
		if ( mode.CostOf( power ) is > 0 and var cost ) mode.Points[IdOf( player )] -= cost;
		if ( power.IsGenerator && mode.Phase != RoundPhase.Off ) mode.Charges[id] = FirstCharge;
		else mode.Finish( power );
	}

	void Finish( PowerPlan power )
	{
		Charges[power.Id] = 1;
		if ( power.IsGenerator ) return;
		Announce( "zmb_poweron" );
		foreach ( var door in Map.Layout.Barriers.Where( x => x.OpensWithPower ) ) Opened[door.Id] = true;
	}

	bool IsAt( PowerPlan power, PlayerController player ) => power.Middle.WithZ( 0 ).Distance( player.WorldPosition.WithZ( 0 ) ) < GeneratorReach && MathF.Abs( power.Middle.z - player.WorldPosition.z ) < GeneratorHeight;

	/// <summary>Generators only go on while someone is there, and stop when they are left alone for too long.</summary>
	void TendCharges()
	{
		if ( !_nextCharge || Charges.Count == 0 || !IsPlaying || Map?.Layout is not { } layout ) return;
		_nextCharge = ChargeStep;
		foreach ( var power in layout.Switches.Where( x => ChargeOf( x.Id ) is > 0 and < 1 ).ToArray() )
		{
			int guards = Alive( Scene ).Count( x => !IsDown( x ) && IsAt( power, x ) );
			float charge = ChargeOf( power.Id ) + (guards > 0 ? guards / GeneratorTime : -1 / GeneratorFade) * ChargeStep;
			if ( charge >= 1 ) Finish( power );
			else if ( charge <= 0 ) Charges.Remove( power.Id );
			else Charges[power.Id] = charge;
		}
	}

	/// <summary>What to tell someone about the generator they guard, or null.</summary>
	string ChargeNear( PlayerController me ) => Charges.Count == 0 || Map?.Layout.Switches.FirstOrDefault( x => ChargeOf( x.Id ) is > 0 and < 1 && IsAt( x, me ) ) is not { } power ? null
		: $"Guard {power.Title}: {ChargeOf( power.Id ) * 100:0}%";

	void PowerAll()
	{
		foreach ( var power in Map?.Layout.Switches ?? [] ) if ( !IsOn( power.Id ) ) Finish( power );
	}

	void ForgetPower() => Charges.Clear();
}
