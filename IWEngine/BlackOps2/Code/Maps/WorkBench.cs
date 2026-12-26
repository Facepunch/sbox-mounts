using BlackOps2.Formats;

namespace BlackOps2;

/// <summary>The parts of what can be built here, as they come together.</summary>
sealed record BenchView( BuildPlan Plan, GameObject[] Parts, GameObject Rest );

/// <summary>A table where players put things together, and take them once they're done.</summary>
[Hide]
public sealed class WorkBench : Component, IShop
{
	internal BenchPlan Plan { get; set; }
	internal BenchView[] Views { get; set; } = [];

	static ZombiesMode Mode => ZombiesMode.Current;

	IEnumerable<Vector3> IShop.Counters => Plan is null || Mode is not { } mode || Views.All( x => mode.IsBuilt( x.Plan ) && !Gives( x.Plan ) ) ? [] : [Plan.Counter];
	static bool Gives( BuildPlan plan ) => plan.Device != Device.None || plan.Gun is not null || plan.Id == BuildKind.Kit;
	string IShop.Verb => "to";
	string IShop.Press => _holds ? "Hold " : "Press ";
	bool _holds;

	/// <summary>What someone would work on here, or could take.</summary>
	internal BuildPlan PlanFor( PlayerController player )
	{
		if ( Mode is not { } mode ) return null;
		var here = Views.Select( x => x.Plan ).Where( x => mode.BenchOf( x ) is not { } bench || bench == Plan.Id ).ToArray();
		return here.FirstOrDefault( x => mode.CanBuild( player, x ) ) ?? here.FirstOrDefault( x => mode.BenchOf( x ) == Plan.Id && mode.IsBuilt( x ) && Gives( x ) ) ?? here.FirstOrDefault( x => !mode.IsBuilt( x ) );
	}

	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player )
	{
		if ( Mode is not { } mode || PlanFor( player ) is not { } plan ) return null;
		if ( mode.Phase == RoundPhase.Off ) return null;
		_holds = !mode.IsBuilt( plan );
		if ( _holds ) return (plan.Work, 0, mode.CanBuild( player, plan ) ? null : "More parts are needed");
		if ( plan.Id == BuildKind.Kit ) return ("turn the Blundergat into the Acid Gat", 0, mode.WhyNoKit( player ));
		if ( plan.Device == Device.None && plan.Gun is null ) return null;
		return ($"take the {plan.Title}", 0, mode.HasThe( player, plan ) ? "You already have this" : null);
	}

	void IShop.Buy( PlayerController player )
	{
		if ( Mode is not { } mode || ((IShop)this).Offer( player ) is not { Problem: null } || PlanFor( player ) is not { } plan ) return;
		if ( mode.IsBuilt( plan ) ) ZombiesMode.TakeBuilt( player, plan.Id );
		else mode.StartWork( this, plan );
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		foreach ( var (plan, parts, rest) in Views )
		{
			bool here = mode.BenchOf( plan ) == Plan.Id, done = here && mode.IsBuilt( plan );
			// The machine itself takes its place
			bool gone = done && plan.Machine is not null;
			bool flies = plan.Id == BuildKind.Plane;
			if ( flies ) gone = mode.IsPlaneAway;
			for ( int i = 0; i < parts.Length; i++ )
				if ( parts[i].IsValid() ) parts[i].Enabled = plan.Id == BuildKind.PowerSwitch && mode.IsThere( plan.Id ) ? !plan.Parts[i].Moves : here && !gone && mode.StateOf( plan, plan.Parts[i] ).Phase == PartPhase.Built;
			if ( rest.IsValid() ) rest.Enabled = (done || flies) && !gone;
		}
	}
}

/// <summary>A part that lies around until someone picks it up.</summary>
[Hide]
public sealed class LoosePart : Component, IShop
{
	internal BuildPlan Plan { get; set; }
	internal BuildPart Part { get; set; }
	internal ModelRenderer Shape { get; set; }

	static ZombiesMode Mode => ZombiesMode.Current;
	bool _lies;

	IEnumerable<Vector3> IShop.Counters => _lies ? [WorldPosition] : [];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => _lies ? ("pick up the part", 0, null) : null;
	void IShop.Buy( PlayerController player ) => ZombiesMode.PickUp( player, Plan.KeyOf( Part ) );

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		var state = mode.StateOf( Plan, Part );
		_lies = state.Phase == PartPhase.Lies && mode.Phase != RoundPhase.Off;
		if ( Shape.IsValid() ) Shape.Enabled = _lies;
		if ( _lies ) WorldTransform = mode.PlaceOf( Part, state );
	}
}
