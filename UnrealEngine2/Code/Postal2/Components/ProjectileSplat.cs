using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public record struct ProjectileSplat( DecalDefinition[] Marks, Vector2 Scale, float NetworkScale, float Life, float Depth )
{
	internal void Place( Vector3 position, Vector3 normal )
	{
		var mark = new GameObject( false, "Projectile splat" ) { NetworkMode = NetworkMode.Never, WorldPosition = position, WorldRotation = Rotation.LookAt( -normal ) };
		var decal = mark.AddComponent<Decal>();
		decal.Decals = [.. Marks];
		decal.Scale = Networking.IsActive ? NetworkScale : Game.Random.Float( Scale.x, Scale.y );
		decal.LifeTime = 2 + Life * (Networking.IsActive ? 1 : 4);
		decal.Depth = Depth;
		decal.Transient = true;
		mark.AddComponent<TemporaryEffect>();
		mark.Enabled = true;
	}
}
