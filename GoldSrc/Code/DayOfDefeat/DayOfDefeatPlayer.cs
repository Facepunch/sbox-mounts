namespace GoldSrc.DayOfDefeat;

/// <summary>
/// Team assignment supplied by the host game for a Day of Defeat player.
/// </summary>
[Title( "Day of Defeat Player" ), Category( "Day of Defeat" )]
public sealed class DayOfDefeatPlayer : Component, Component.IDamageable.IEvents
{
	[Sync( SyncFlags.FromHost )] int TeamValue { get; set; }
	[Property]
	public ObjectiveTeam Team
	{
		get => (ObjectiveTeam)TeamValue;
		set => TeamValue = (int)value;
	}
	[Sync( SyncFlags.FromHost )] public ObjectiveItem CarriedObjective { get; internal set; }

	PlayerController _controller;
	Speed _walk, _run, _duck;
	bool _slowed;

	[Rpc.Host( NetFlags.OwnerOnly )]
	public void DropObjective()
	{
		if ( CarriedObjective.IsValid() ) CarriedObjective.Drop( this );
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( death.Victim == GameObject && CarriedObjective.IsValid() ) CarriedObjective.Drop( this );
	}

	protected override void OnUpdate()
	{
		var player = GetComponent<PlayerController>();
		if ( !player.IsValid() || player.IsProxy || !CarriedObjective.IsValid() )
		{
			RestoreSpeed();
			return;
		}

		if ( !_slowed )
		{
			_controller = player;
			_walk = new( player.WalkSpeed );
			_run = new( player.RunSpeed );
			_duck = new( player.DuckedSpeed );
			_slowed = true;
		}

		var scale = CarriedObjective.CarrySpeed;
		player.WalkSpeed = _walk.Apply( player.WalkSpeed, scale );
		player.RunSpeed = _run.Apply( player.RunSpeed, scale );
		player.DuckedSpeed = _duck.Apply( player.DuckedSpeed, scale );
	}

	protected override void OnDisabled() => RestoreSpeed();

	void RestoreSpeed()
	{
		if ( !_slowed ) return;
		_slowed = false;
		if ( !_controller.IsValid() ) return;
		_controller.WalkSpeed = _walk.Apply( _controller.WalkSpeed, 1 );
		_controller.RunSpeed = _run.Apply( _controller.RunSpeed, 1 );
		_controller.DuckedSpeed = _duck.Apply( _controller.DuckedSpeed, 1 );
		_controller = null;
	}

	struct Speed( float initial )
	{
		float _original = initial;
		float _applied = initial;

		internal float Apply( float current, float scale )
		{
			if ( current != _applied ) _original = current;
			return _applied = _original * scale;
		}
	}
}
