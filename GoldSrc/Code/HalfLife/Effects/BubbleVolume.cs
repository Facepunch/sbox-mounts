using GoldSrc.Bsp;
using GoldSrc.Maps;

namespace GoldSrc.HalfLife;

public sealed class BubbleVolume : MapEntity
{
	[Property] public Vector3 Size { get; set; }
	[Property] public Vector3 Current { get; set; }
	[Property] public int Density { get; set; }
	[Property] public float Interval { get; set; }
	[Property] public bool StartOn { get; set; }

	[Sync( SyncFlags.FromHost )] float FirstBurst { get; set; } = -1;
	float _schedule = -1, _nextBurst;
	ParticleEffect _particles;

	internal static BubbleVolume Create( Entity entity, BBox bounds )
	{
		var go = MapBuilder.CreatePoint( entity );
		go.NetworkMode = NetworkMode.Object;
		go.WorldPosition += bounds.Center;
		go.WorldRotation = Rotation.Identity;
		var volume = go.AddComponent<BubbleVolume>();
		volume.Size = bounds.Size;
		var yaw = entity.Angles.yaw;
		if ( yaw != 0 ) volume.Current = Rotation.FromYaw( yaw ).Forward * entity.GetInt( "current", entity.GetInt( "speed" ) );
		volume.Density = (byte)entity.GetInt( "density" );
		volume.Interval = System.Math.Max( 0.5f, 2.5f - 0.1f * entity.GetInt( "frequency" ) );
		volume.StartOn = (entity.SpawnFlags & 1) == 0;
		return volume;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost && StartOn ) FirstBurst = Time.Now + 2;
	}

	public override void Trigger( GameObject activator = null )
	{
		if ( FirstBurst < 0 ) TurnOn(); else TurnOff();
	}

	public override void TurnOn( GameObject activator = null )
	{
		if ( CanTrigger && Networking.IsHost ) FirstBurst = Time.Now + 0.1f;
	}

	public override void TurnOff( GameObject activator = null )
	{
		if ( CanTrigger && Networking.IsHost ) FirstBurst = -1;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || FirstBurst < 0 || Time.Now < FirstBurst || Interval <= 0 ) return;
		if ( _schedule == FirstBurst && Time.Now < _nextBurst ) return;
		_schedule = FirstBurst;
		_nextBurst = Time.Now + Interval - (Time.Now - FirstBurst) % Interval;
		if ( !_particles.IsValid() )
		{
			if ( Sandbox.Mounting.Directory.Get( "hl1" ) is not HalfLifeMount mount ||
				mount.GetIndexedSprite( "bubble" ) is not { } sprite ) return;
			var go = new GameObject( GameObject, true, "Bubbles" ) { NetworkMode = NetworkMode.Never };
			_particles = go.AddComponent<ParticleEffect>();
			Blast.ConfigureBubbles( _particles, sprite );
			_particles.Lifetime = new ParticleFloat( System.Math.Max( 0, Size.z / 140 - 0.1f ), System.Math.Max( 0, Size.z / 80 - 0.1f ) );
		}

		var bottom = WorldPosition - Size * 0.5f;
		for ( int i = 0; i <= Density; ++i )
		{
			var position = bottom + new Vector3( Game.Random.Float( Size.x ), Game.Random.Float( Size.y ), 0 );
			if ( _particles.Emit( position, 0 ) is not { } bubble ) break;
			var lifetime = bubble.DeathTime - bubble.BornTime;
			bubble.Velocity = Current + Vector3.Up * (Size.z / (lifetime + 0.1f));
		}
	}
}
