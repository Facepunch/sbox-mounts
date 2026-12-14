using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

public sealed class Armagon : Monster
{
	[Property] public SkinnedModelRenderer Torso { get; set; }
	[Property] public Graph TorsoIdle { get; set; }
	[Property] public Graph TorsoWalk { get; set; }
	[Property] public Graph LegsFire { get; set; }
	[Property] public Graph TorsoFire { get; set; }
	[Property] public Graph LegsWalkFire { get; set; }
	[Property] public Graph TorsoWalkFire { get; set; }
	[Property] public string ServoSound { get; set; }
	[Property] public string MissileSound { get; set; }
	[Property] public string FootfallSound { get; set; }
	[Property] public Skill Difficulty { get; set; } = Skill.Normal;
	public enum Salvo { None, Rockets, Lasers }
	[Sync( SyncFlags.FromHost )] private Salvo Firing { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Advancing { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince FireTime { get; set; }
	private int volleys;
	private int lastTick;
	private GameObject enemy;
	[Property] public Graph LegsTransition { get; set; }
	[Property] public Graph TorsoTransition { get; set; }
	[Property] public Graph TorsoDeath { get; set; }
	[Property] public string RepelSound { get; set; }
	[Property] public string PainSound { get; set; }
	[Property] public string ExplosionSprite { get; set; }
	[Property] public string ExplosionSound { get; set; }
	[Property] public string ShortExplosionSound { get; set; }
	[Sync( SyncFlags.FromHost )] private bool Walking { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince PoseTime { get; set; }
	private TimeUntil release;
	private bool charging;
	protected override float GibThreshold => float.NegativeInfinity;

	internal void SetSkill( Skill skill )
	{
		Difficulty = skill;
		Health = MaxHealth = skill switch { Skill.Easy => 2000, Skill.Normal => 2500, _ => 3500 };
	}

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Firing != Salvo.None || charging || release > 0 || !Senses.IsValid() ) return;
		var target = Senses.FindBestTarget();
		if ( !target.IsValid() ) return;
		float distance = WorldPosition.Distance( target.WorldPosition );
		if ( distance >= 200 || !target.GetComponent<PlayerController>().IsValid() )
		{
			enemy = target;
			Firing = Game.Random.Float() < 0.5f ? Salvo.Rockets : Salvo.Lasers;
			FireTime = 0;
			volleys = 0;
			lastTick = -1;
			Advancing = distance >= 450;
			return;
		}
		PlayVoice( RepelSound );
		charging = true;
		release = 0.5f;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Health <= 0 ) return;
		if ( Firing != Salvo.None )
		{
			int tick = (int)(FireTime * 10);
			if ( Advancing )
			{
				int frameIndex = System.Math.Clamp( tick, 0, 11 );
				SetPose( Renderer, LegsWalkFire, frameIndex );
				SetPose( Torso, TorsoWalkFire, frameIndex );
				if ( !Networking.IsHost ) return;
				while ( lastTick < frameIndex && enemy.IsValid() )
				{
					++lastTick;
					Advance();
					if ( lastTick is 1 or 7 ) MapAudio.Play( ServoSound, WorldPosition, 0.5f );
					if ( lastTick is 3 or 9 ) PlayVoice( FootfallSound );
					if ( lastTick is 5 or 10 && Weapon is ArmagonAttack gun )
						gun.Fire( this, enemy, Firing == Salvo.Lasers, lastTick == 5 ? 1 : -1 );
				}
				if ( tick >= 12 || !enemy.IsValid() ) Firing = Salvo.None;
				return;
			}
			int pairs = Firing == Salvo.Lasers ? 5 : 3;
			int recover = 8 + pairs * 2;
			int pose = tick < 8 ? tick : tick < recover ? 8 + tick % 2 : System.Math.Min( 10 + tick - recover, 11 );
			SetPose( Renderer, LegsFire, pose );
			SetPose( Torso, TorsoFire, pose );
			if ( Networking.IsHost )
			{
				if ( lastTick < 5 && tick >= 5 ) PlayVoice( FootfallSound );
				lastTick = tick;
				while ( enemy.IsValid() && volleys < pairs && tick >= 8 + 2 * volleys )
				{
					volleys++;
					if ( Weapon is ArmagonAttack gun ) gun.Fire( this, enemy, Firing == Salvo.Lasers );
				}
				if ( tick >= recover + 2 || !enemy.IsValid() ) Firing = Salvo.None;
			}
			return;
		}
		if ( Networking.IsHost )
		{
			if ( Walking != IsTravelling ) { Walking = IsTravelling; PoseTime = 0; }
			if ( charging && release <= 0 )
			{
				charging = false;
				release = 0.1f;
				Repulse();
			}
		}
		float frame = Walking ? (float)PoseTime * 10 % 12 : (float)PoseTime * 5 % 20;
		SetPose( Renderer, Walking ? Run : Idle, frame );
		SetPose( Torso, Walking ? TorsoWalk : TorsoIdle, frame );
	}

	internal static void SetPose( SkinnedModelRenderer model, Graph graph, float frame )
	{
		if ( !model.IsValid() || !graph.IsValid() ) return;
		if ( model.Animation.Graph != graph ) model.Animation.Graph = graph;
		model.Animation.Parameters.TrySet( "frame", frame );
	}

	private void Advance()
	{
		var hull = GetComponent<BoxCollider>();
		if ( !hull.IsValid() ) return;
		var start = WorldPosition + Vector3.Up * 0.1f;
		var bounds = BBox.FromPositionAndSize( hull.Center, hull.Scale );
		var trace = Scene.Trace.Box( bounds, start, start ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger" );
		var step = new CharacterControllerHelper( trace, start, WorldRotation.Forward.WithZ( 0 ).Normal * 140 ) { MaxStandableAngle = 46 };
		step.TryMoveWithStep( 0.1f, 18 );
		var ground = step.TraceFromTo( step.Position, step.Position + Vector3.Down * 18.1f );
		if ( ground.Hit && !ground.StartedSolid && ground.Normal.z > 0.69f )
			WorldPosition = ground.EndPosition + Vector3.Up * 0.05f;
	}

	private void Repulse()
	{
		foreach ( var player in Scene.GetAll<PlayerController>() )
		{
			if ( !player.Active || player.GetComponent<IDamageable>() is not { Health: > 0 } || WorldPosition.Distance( player.WorldPosition ) > 300 ) continue;
			if ( Scene.Trace.Ray( Renderer.WorldPosition, player.EyePosition ).IgnoreGameObjectHierarchy( GameObject )
				.IgnoreGameObjectHierarchy( player.GameObject ).WithoutTags( "trigger" ).Run().Hit ) continue;
			Push( player, (player.WorldPosition + Vector3.Up * 24 - WorldPosition).Normal * 1500 );
		}
		Blast.Damage( this, GameObject, Renderer.WorldPosition, 60, this );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private static void Push( PlayerController player, Vector3 velocity )
	{
		if ( !player.IsValid() || player.IsProxy || !player.Body.IsValid() ) return;
		player.PreventGrounding( 0.1f );
		player.Body.Velocity += velocity;
	}

	protected override void OnPain( float damage )
	{
		if ( damage < 25 || NextPain > 0 ) return;
		NextPain = 2;
		PlayVoice( PainSound );
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		var death = corpse.AddComponent<ArmagonDeath>();
		death.Legs = corpse.GetComponent<SkinnedModelRenderer>();
		death.LegsTransition = LegsTransition;
		death.TorsoTransition = TorsoTransition;
		death.LegsDeath = Death;
		death.TorsoDeath = TorsoDeath;
		death.Gibs = Gibs;
		death.ExplosionSprite = ExplosionSprite;
		death.ExplosionSound = ExplosionSound;
		death.ShortExplosionSound = ShortExplosionSound;
		SetPose( death.Legs, LegsTransition, 0 );
		death.Age = 0;
		if ( !Torso.IsValid() ) return;
		death.Torso = new GameObject( corpse, true, "Torso" ) { WorldTransform = Torso.WorldTransform }.AddComponent<SkinnedModelRenderer>();
		death.Torso.Model = Torso.Model;
		death.Torso.UseAnimGraph = true;
		SetPose( death.Torso, TorsoTransition, 0 );
	}
}

public sealed class ArmagonAttack : Launcher
{
	[Property] public Model Bolt { get; set; }
	[Property] public string LaserSound { get; set; }
	[Property] public string Ricochet { get; set; }
	[Property] public string Impact { get; set; }
	public override void PrimaryAttack() => PostWeaponEvent( MonsterAttack.Windup );

	internal void Fire( Armagon boss, GameObject target, bool laser, int barrel = 0 )
	{
		if ( (laser ? Bolt : Missile) is not { IsError: false } ) return;
		var forward = boss.WorldRotation.Forward;
		var muzzle = boss.WorldPosition + Vector3.Up * 66 + forward * 84;
		var aim = target.GetComponent<PlayerController>()?.EyePosition ?? target.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
		var velocity = target.GetComponent<Rigidbody>()?.Velocity ?? Vector3.Zero;
		float cone = boss.Difficulty switch { Skill.Easy => 0.9f, Skill.Normal => 0.85f, _ => 0.75f };
		MapAudio.Play( laser ? LaserSound : boss.MissileSound, muzzle );
		for ( int side = -1; side <= 1; side += 2 )
		{
			if ( barrel != 0 && barrel != side ) continue;
			var origin = muzzle + boss.WorldRotation.Right * (side * 40);
			var ray = aim - origin;
			if ( boss.Difficulty != Skill.Easy ) ray += velocity * (ray.Length / 1000);
			var direction = ray.Normal;
			if ( direction.Dot( forward ) <= cone ) direction = forward;
			var rotation = Rotation.LookAt( direction );
			if ( laser ) LaserBolt.Launch( GameObject, boss.GameObject, new Transform( origin, rotation ), Bolt, 18, Impact, Ricochet );
			else SpawnProjectile( boss.GameObject, origin, rotation, direction * 1000, 120 );
		}
	}
}

[Hide]
public sealed class ArmagonDeath : Component
{
	[Property] public SkinnedModelRenderer Legs { get; set; }
	[Property] public SkinnedModelRenderer Torso { get; set; }
	[Property] public Graph LegsTransition { get; set; }
	[Property] public Graph TorsoTransition { get; set; }
	[Property] public Graph LegsDeath { get; set; }
	[Property] public Graph TorsoDeath { get; set; }
	[Property] public string[] Gibs { get; set; }
	[Property] public string ExplosionSprite { get; set; }
	[Property] public string ExplosionSound { get; set; }
	[Property] public string ShortExplosionSound { get; set; }
	[Sync( SyncFlags.FromHost )] public TimeSince Age { get; set; }
	private int lastBurst = -1;
	private int explosions;
	private bool torsoFinished;
	protected override void OnUpdate()
	{
		float pose = (float)Age * 5;
		bool transition = pose < 2;
		float frame = transition ? System.Math.Clamp( pose, 0, 1 ) : System.Math.Min( pose - 2, 11 );
		Armagon.SetPose( Legs, transition ? LegsTransition : LegsDeath, frame );
		Armagon.SetPose( Torso, transition ? TorsoTransition : TorsoDeath, frame );
		int tick = (int)(Age * 10);
		while ( Networking.IsHost && explosions < 30 && tick >= 26 + explosions )
		{
			explosions++;
			var offset = new Vector3( Game.Random.Float( -20, 20 ), Game.Random.Float( -20, 20 ), Game.Random.Float( -20, 20 ) );
			var origin = WorldPosition + Vector3.Up * 80 + offset;
			Blast.Damage( this, GameObject, origin, 10 );
			if ( ExplosionSprite is not null ) Blast.Show( ExplosionSprite, origin );
			MapAudio.Play( ShortExplosionSound, origin, 0.5f );
		}
		if ( tick is >= 27 and <= 52 && tick != lastBurst )
		{
			lastBurst = tick;
			ThrowParts( 1, -100 );
		}
		if ( tick >= 54 && !torsoFinished ) FinishTorso( tick );
		if ( tick >= 55 ) Enabled = false;
	}

	private void FinishTorso( int tick )
	{
		torsoFinished = true;
		if ( Torso.IsValid() ) Torso.Enabled = false;
		if ( Networking.IsHost )
		{
			if ( ExplosionSprite is not null ) Blast.Show( ExplosionSprite, WorldPosition );
			MapAudio.Play( ExplosionSound, WorldPosition );
		}
		if ( tick == 54 || lastBurst >= 0 ) ThrowParts( 3, -200 );
	}

	private void ThrowParts( int count, float health )
	{
		if ( Application.IsHeadless || Gibs is null ) return;
		foreach ( var path in Gibs )
		{
			if ( path is null || Model.Load( path ) is not { IsError: false } model ) continue;
			for ( int i = 0; i < count; ++i )
				Gib.Throw( model, WorldTransform, health, NetworkMode.Never )
					.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Game.Random.Float( 10, 20 );
		}
	}
}
