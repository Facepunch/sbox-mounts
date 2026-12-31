namespace IWEngine.WorldAtWar;

/// <summary>Turns on the power for the whole map.</summary>
[Hide]
public sealed class PowerSwitch : Component, IShop
{
	const float ThrowTime = 0.3f, ThrowAngle = -90;
	const string Sparks = "env/electrical/fx_elec_player_md";

	internal PowerPlan Plan { get; set; }
	internal GameObject Handle { get; set; }

	bool _on, _checked;
	TimeSince _since;

	static ZombiesMode Mode => ZombiesMode.Current;

	string IShop.Id => "power";
	IEnumerable<Vector3> IShop.Counters => Plan is null || _on ? [] : [Plan.Counter];
	string IShop.Verb => "to";
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => _on ? null : ("turn on the power", 0, null);
	bool IShop.Sell( PlayerController player ) => Mode?.TurnOn() == true;

	// Maps are built while another clock runs
	protected override void OnStart() => _since = 10;

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		bool on = mode.IsPowered;
		if ( on != _on )
		{
			_on = on;
			_since = _checked ? 0 : 10;
			if ( on && _checked )
			{
				var at = Plan.Counter + Vector3.Up * 50;
				(Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds?.PlayAt( "switch_flip", at );
				Effects.Play( Scene, Sparks, at );
			}
		}
		_checked = true;
		if ( !Handle.IsValid() || Plan.Handle is null ) return;
		float done = Math.Clamp( _since / ThrowTime, 0, 1 );
		Handle.WorldRotation = Plan.Handle.At.Rotation * Rotation.FromRoll( ThrowAngle * (_on ? done : 1 - done) );
	}
}
