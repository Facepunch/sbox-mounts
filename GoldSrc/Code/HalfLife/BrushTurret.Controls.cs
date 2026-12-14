using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed partial class BrushTurret
{
	[Property] public bool Controllable { get; set; }
	internal PlayerController Operator { get; private set; }
	Vector3 _controlOrigin;
	BaseInventoryItem _holstered;
	TurretOperator _input;
	bool _firing;
	TimeUntil _cooldown;

	public override void SetValue( float value, GameObject activator = null )
	{
		if ( Controllable && value == 2 )
		{
			if ( Networking.IsHost && _firing && Operator.IsValid() && Operator.GameObject == activator ) FireControlled();
			return;
		}
		Trigger( activator );
	}

	void ToggleOperator( GameObject activator )
	{
		if ( !Networking.IsHost || !CanTrigger || !activator.IsValid() || activator.GetComponent<PlayerController>() is not { } player ) return;
		if ( Operator.IsValid() )
		{
			if ( Operator == player ) ReleaseOperator();
			return;
		}
		if ( !IsMasterTriggered( activator ) || MapState.PlayerVitals( player ) is not { Health: > 0 } || player.GetComponent<TurretOperator>().IsValid() ) return;
		Operator = player;
		_controlOrigin = player.WorldPosition;
		var inventory = player.GetComponentInChildren<BaseInventoryComponent>();
		_holstered = inventory?.ActiveItem;
		inventory?.ForceHolster();
		_input = player.GameObject.AddComponent<TurretOperator>();
		_input.Gun = this;
		player.Network.Refresh( _input );
	}

	void UpdateOperator()
	{
		if ( !Operator.IsValid() || !_input.IsValid() || MapState.PlayerVitals( Operator ) is not { Health: > 0 } ||
			Operator.WorldPosition.DistanceSquared( _controlOrigin ) >= 30 * 30 )
		{
			ReleaseOperator();
			return;
		}
		Aim( (Operator.EyeAngles - Center).Normal, Time.Delta );
		if ( _firing ) FireControlled();
	}

	void FireControlled()
	{
		if ( _cooldown > 0 ) return;
		_cooldown = 1 / FireRate;
		Discharge( WorldPosition + WorldRotation * Barrel, 1 );
	}

	internal void SetOperatorInput( PlayerController player, bool fire, bool release )
	{
		if ( !Networking.IsHost || !Operator.IsValid() || player != Operator ) return;
		if ( release ) ReleaseOperator();
		else _firing = fire;
	}

	void ReleaseOperator()
	{
		if ( _input.IsValid() ) _input.Destroy();
		if ( Operator.IsValid() && _holstered.IsValid() && _holstered.Inventory.IsValid() &&
			_holstered.Inventory == Operator.GetComponentInChildren<BaseInventoryComponent>() && MapState.PlayerVitals( Operator ) is { Health: > 0 } )
			_holstered.Inventory.Switch( _holstered );
		Operator = null;
		_holstered = null;
		_input = null;
		_firing = false;
		Turning = false;
		_lastTarget = null;
		_nextShot = null;
		_think = 1;
	}

	protected override void OnDisabled()
	{
		if ( Networking.IsHost ) Turning = false;
		_rotateSound?.Stop();
		if ( Networking.IsHost && Operator is not null ) ReleaseOperator();
	}
}

public sealed class TurretOperator : Component, PlayerController.IEvents
{
	[Sync( SyncFlags.FromHost )] public BrushTurret Gun { get; set; }
	bool _held, _canRelease;

	void PlayerController.IEvents.PreInput()
	{
		if ( IsProxy || !Gun.IsValid() ) return;
		bool fire = Input.Down( "attack1" );
		bool release = _canRelease && Input.Pressed( "use" );
		_canRelease |= !Input.Down( "use" );
		if ( fire != _held || release )
		{
			_held = fire;
			SendInput( fire, release );
		}
		Input.Clear( "attack1" );
		Input.Clear( "attack2" );
		Input.Clear( "use" );
	}

	[Rpc.Host]
	void SendInput( bool fire, bool release )
	{
		if ( Rpc.Caller is { } caller && caller != (Network.Owner ?? Connection.Local) ) return;
		if ( Gun.IsValid() ) Gun.SetOperatorInput( GetComponent<PlayerController>(), fire, release );
	}
}
