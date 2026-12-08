using System;
using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class VehicleControls : MapEntity
{
	[Property] public BBox Bounds { get; set; }

	internal static VehicleControls Create( Entity entity, BBox bounds )
	{
		var controls = MapBuilder.CreatePoint( entity ).AddComponent<VehicleControls>();
		controls.Bounds = bounds;
		return controls;
	}

	protected override void OnStart()
	{
		if ( !Map.IsValid() || Map.FindAll( Target ).OfType<BrushVehicle>().FirstOrDefault() is not {} vehicle ) return;
		var offset = LocalPosition - vehicle.PlacedOrigin;
		vehicle.Controls = new BBox( Bounds.Mins + offset, Bounds.Maxs + offset );
		GameObject.Destroy();
	}
}

public sealed class VehicleDriver : Component, PlayerController.IEvents
{
	[Sync( SyncFlags.FromHost )] public BrushVehicle Vehicle { get; set; }
	int _throttle, _steer;
	bool _canRelease;

	void PlayerController.IEvents.PreInput()
	{
		if ( IsProxy || !Vehicle.IsValid() ) return;
		int throttle = Math.Sign( Input.AnalogMove.x ), steer = Math.Sign( Input.AnalogMove.y );
		bool release = (_canRelease && Input.Pressed( "use" )) || Input.Pressed( "jump" );
		_canRelease |= !Input.Down( "use" );
		if ( throttle != _throttle || steer != _steer || release )
		{
			_throttle = throttle;
			_steer = steer;
			Send( throttle, steer, release );
		}
		Input.AnalogMove = default;
		Input.Clear( "use" );
	}

	[Rpc.Host]
	void Send( int throttle, int steer, bool release )
	{
		if ( Rpc.Caller is {} caller && caller != (Network.Owner ?? Connection.Local) ) return;
		if ( Vehicle.IsValid() ) Vehicle.InputFrom( this, throttle, steer, release );
	}
}
