using Sandbox.Npcs.Layers;

namespace Quake;

[Hide]
public sealed class SwimLayer : FlyingLayer
{
	private LiquidMap water;

	protected override void OnStart()
	{
		base.OnStart();
		water = Scene.GetAllComponents<LiquidMap>().FirstOrDefault( map => map.Bounds.Contains( map.WorldTransform.PointToLocal( WorldPosition + Vector3.Up * 24 ) ) );
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost || !Npc.IsValid() ) return;
		var before = WorldPosition;
		bool inMapWater = InMapWater( before );
		Bounds = inMapWater ? FlyingBounds.Anywhere : FlyingBounds.WaterOnly;
		base.OnUpdate();
		if ( inMapWater && WorldPosition != before && !InMapWater( WorldPosition ) && !Npc.PhysicsCarrier.IsValid() )
		{
			WorldPosition = before;
			Velocity = Vector3.Zero;
		}
	}

	private bool InMapWater( Vector3 feet ) => water.IsValid() && water.Sample( feet + Vector3.Up * 24 ) != LiquidMap.Liquid.Dry;
}
