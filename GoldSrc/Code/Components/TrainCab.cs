namespace GoldSrc.Maps;

[Hide]
public sealed class TrainCab : Component, Component.IPressable
{
	[Property] public TrackTrain Train { get; set; }

	private bool CanPress( PlayerController player ) => player.IsValid() && Train.IsValid() && Train.OnControls( player.GameObject )
		&& player.GroundObject.IsValid() && player.GroundObject.GetComponentInParent<TrackTrain>() == Train;

	bool IPressable.CanPress( IPressable.Event e ) => e.Source.IsValid() && CanPress( e.Source.GetComponentInParent<PlayerController>() );

	bool IPressable.Press( IPressable.Event e )
	{
		var player = e.Source.IsValid() ? e.Source.GetComponentInParent<PlayerController>() : null;
		if ( !CanPress( player ) ) return false;
		Drive( player );
		return true;
	}

	[Rpc.Host]
	private void Drive( PlayerController player )
	{
		if ( !player.IsValid() || !Train.IsValid() || !Train.OnControls( player.GameObject ) ) return;
		if ( Rpc.Caller is { } caller && caller != (player.Network.Owner ?? Connection.Local) ) return;
		var driver = player.GetOrAddComponent<TrainDriver>();
		if ( driver.Train.IsValid() ) return;
		driver.Train = Train;
		player.Network.Refresh( driver );
	}
}

[Hide]
public sealed class TrainDriver : Sandbox.Movement.MoveModeWalk, PlayerController.IEvents
{
	[Sync( SyncFlags.FromHost )] public TrackTrain Train { get; set; }
	private int _previous;
	private bool _releasedUse;

	public override int Score( PlayerController controller ) => Train.IsValid() ? int.MaxValue : -1;
	public override Vector3 UpdateMove( Rotation eyes, Vector3 input ) => Vector3.Zero;

	void PlayerController.IEvents.PreInput()
	{
		if ( IsProxy ) return;
		if ( !Train.IsValid() )
		{
			_previous = 0;
			_releasedUse = false;
			return;
		}
		var move = Input.AnalogMove;
		var ground = GetComponent<PlayerController>()?.GroundObject;
		bool leave = !ground.IsValid() || ground.GetComponentInParent<TrackTrain>() != Train || (_releasedUse && Input.Pressed( "use" )) || Input.Pressed( "jump" ) || move.y != 0;
		_releasedUse |= !Input.Down( "use" );
		int direction = System.Math.Sign( move.x );
		if ( leave || (direction != 0 && direction != _previous) ) Command( direction, leave );
		_previous = direction;
		Input.Clear( "use" );
	}

	[Rpc.Host]
	private void Command( int direction, bool leave )
	{
		if ( Rpc.Caller is { } caller && caller != (Network.Owner ?? Connection.Local) ) return;
		if ( leave || !CanDrive() ) Train = null;
		else Train.SetValue( System.Math.Sign( direction ), GameObject );
	}

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && Train.IsValid() && !CanDrive() ) Train = null;
	}

	private bool CanDrive() => Train.IsValid() && GetComponent<PlayerController>() is { } player && Train.OnControls( GameObject )
		&& MapState.PlayerVitals( player ) is { Health: > 0 };
}
