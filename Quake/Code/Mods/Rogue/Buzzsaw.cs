namespace Quake.Mods.Rogue;

[Hide]
public sealed class Buzzsaw : Component
{
	[Property] public SkinnedModelRenderer Blade { get; set; }
	[Property] public BoxCollider Field { get; set; }
	[Property] public Vector3[] Route { get; set; }
	[Property] public int LoopTo { get; set; }
	[Property] public float Step { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public bool Automatic { get; set; }
	[Property] public string MotorSound { get; set; }
	[Property] public string HitSound { get; set; }
	[Property] public Model Debris { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Running { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince Age { get; set; }
	private TimeUntil startup, motor, contact;
	private int corner, stepNumber;
	private bool posed;
	private readonly HashSet<GameObject> struck = [];

	protected override void OnStart()
	{
		startup = 0.2f;
		motor = Game.Random.Float( 0, 2 );
	}

	public void Activate()
	{
		if ( !Networking.IsHost || (Running && Route is not { Length: > 0 }) ) return;
		corner = stepNumber = 0;
		Age = 0;
		Running = true;
	}

	protected override void OnUpdate()
	{
		if ( Application.IsHeadless || !Running || !Blade.IsValid() ) return;
		float t = Age;
		int frame = (int)(t * 10);
		if ( frame == 0 ) return;
		Blade.LocalRotation = Rotation.FromPitch( -60 * frame + 60 * (t - 0.1f) );
		if ( !posed && Route is { Length: > 0 } )
		{
			Blade.Morphs.Set( AliasModel.Channel( 1 ), 1, 0 );
			posed = true;
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		if ( !Running && Automatic && startup <= 0 ) Activate();
		if ( !Running || !Field.IsValid() ) return;
		int step = (int)(Age * 10);
		var direction = Vector3.Zero;
		if ( Route is { Length: > 0 } && corner >= 0 )
		{
			direction = (Route[corner] - WorldPosition).Normal;
			if ( step > stepNumber )
			{
				WorldPosition += direction * System.MathF.Min( Step, Route[corner].Distance( WorldPosition ) );
				if ( Field.GetWorldBounds().Grow( 8 ).Contains( Route[corner] ) )
					corner = corner + 1 < Route.Length ? corner + 1 : LoopTo;
			}
		}
		stepNumber = step;
		if ( step > 0 && motor <= 0 )
		{
			MapAudio.Play( MotorSound, WorldPosition, 0.2f );
			motor = 1;
		}
		struck.Clear();
		foreach ( var other in Field.Touching )
		{
			if ( !other.IsValid() || other.GetComponentInParent<IDamageable>() is not Component victim
				|| (victim is not Sandbox.Npcs.BaseNpc && !victim.GetComponent<PlayerController>().IsValid()) || !struck.Add( victim.GameObject ) ) continue;
			if ( contact <= 0 )
			{
				MapAudio.Play( HitSound, WorldPosition );
				contact = 2;
			}
			if ( victim.GetComponent<Rigidbody>() is { } body )
				PushVolume.SetVelocity( body, (direction * 200).WithZ( 200 ) );
			((IDamageable)victim).OnDamage( new DamageInfo( Damage, GameObject, GameObject ) { Origin = WorldPosition, Position = victim.WorldPosition } );
			MeatSpray.Emit( Debris, WorldPosition, direction * 200 );
		}
	}
}
