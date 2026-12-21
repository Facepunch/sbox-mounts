using Sandbox.Animation;

namespace Quake.Mods.Rogue;

public sealed class Guardian : Monster
{
	[Property] public Graph Rise { get; set; }
	[Property] public Graph Volley { get; set; }
	[Property] public Graph Stab { get; set; }
	[Property] public Graph HeavyStab { get; set; }
	[Property] public Graph Shove { get; set; }
	[Property] public Graph[] Pains { get; set; }
	[Property] public Model Bolt { get; set; }
	[Property] public string WakeSound { get; set; }
	[Property] public string FireSound { get; set; }
	[Property] public string ImpactSound { get; set; }
	[Property] public string PainSound { get; set; }
	[Sync( SyncFlags.FromHost )] private Graph Action { get; set; }
	[Sync( SyncFlags.FromHost )] private TimeSince Elapsed { get; set; }
	[Property] public Transform[] Destinations { get; set; }
	[Property] public string CopyPrefab { get; set; }
	private int copies;
	private float duration, strike;
	private GameObject enemy;
	protected override float GibThreshold => float.NegativeInfinity;

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		Begin( Rise, 3 );
		PlayVoice( WakeSound );
	}

	private void Begin( Graph graph, float length, float contact = float.PositiveInfinity )
	{
		Action = graph;
		Elapsed = 0;
		duration = length;
		strike = contact;
	}

	protected override void BeginWeaponAttack()
	{
		if ( !Networking.IsHost || Action.IsValid() || !Senses.IsValid() ) return;
		enemy = Senses.FindBestTarget();
		if ( !enemy.IsValid() ) return;
		if ( WorldPosition.Distance( enemy.WorldPosition ) > 90 ) Begin( Volley, 0.9f, 0.3f );
		else
		{
			float roll = Game.Random.Float();
			if ( roll < 0.5f ) Begin( HeavyStab, 1.7f, 0.9f );
			else if ( roll < 0.75f ) Begin( Stab, 1.2f, 0.6f );
			else Begin( Shove, 1.2f, 0.8f );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Health <= 0 || !Renderer.IsValid() ) return;
		if ( Networking.IsHost && Action.IsValid() )
		{
			if ( Elapsed >= strike )
			{
				strike = float.PositiveInfinity;
				if ( Action == Pains[0] || Action == Pains[1] ) SpawnCopy();
				else if ( enemy.IsValid() ) Strike();
			}
			if ( Elapsed >= duration ) Action = null;
		}
		var skin = Action == Rise ? Elapsed < 1.4f ? "Skin 2" : "Skin 1" : "Skin 0";
		if ( Renderer.MaterialGroup != skin ) Renderer.MaterialGroup = skin;
		var graph = Action ?? (IsTravelling ? TravelGraph : Idle);
		if ( Renderer.Animation.Graph != graph ) Renderer.Animation.Graph = graph;
	}

	private void Strike()
	{
		var delta = enemy.WorldPosition - WorldPosition;
		if ( Scene.Trace.Ray( Renderer.WorldPosition, enemy.WorldPosition + Vector3.Up * 24 )
			.IgnoreGameObjectHierarchy( GameObject ).IgnoreGameObjectHierarchy( enemy ).WithoutTags( "trigger" ).Run().Hit ) return;
		if ( Action == Shove )
		{
			if ( delta.Length > 100 ) return;
			Hit( enemy, Game.Random.Float( 10, 20 ) );
			if ( enemy.GetComponent<Rigidbody>() is { } body ) body.Velocity = (WorldRotation.Forward + Vector3.Up) * 100;
			return;
		}
		bool volley = Action == Volley;
		if ( !volley && delta.Length <= 90 )
		{
			Hit( enemy, Game.Random.Float( 20, 30 ) );
			PlayVoice( ImpactSound );
			return;
		}
		var origin = Renderer.WorldPosition + WorldRotation.Forward * (volley ? 30 : 80) + WorldRotation.Right * (volley ? 8.5f : 4);
		if ( volley ) origin += Vector3.Up * 16;
		float spread = delta.Length > 400 ? 0.04f : 0.1f;
		for ( int i = -1; i <= 1; i++ )
			Nail.Launch( GameObject, GameObject, Bolt, new Transform( origin, Rotation.LookAt( delta.Normal + WorldRotation.Right * (i * spread) ) ), 15, 600, 5, ImpactSound, impact: Nail.ImpactKind.Laser );
		PlayVoice( FireSound );
	}

	protected override void OnDamaging( IDamageable.DamageEvent hit )
	{
		base.OnDamaging( hit );
		if ( Action == Rise ) hit.Cancelled = true;
	}

	protected override void OnPain( float damage )
	{
		if ( Level.IsValid() && Level.Skill == Skill.Nightmare )
		{
			if ( Game.Random.Float() > 0.5f ) SpawnCopy();
			return;
		}
		if ( NextPain > 0 || Game.Random.Float() > 0.25f ) return;
		int pain = Game.Random.Float() > 0.6f ? 1 : 0;
		Begin( Pains[pain], pain == 0 ? 1 : 0.7f, pain == 0 ? 0.9f : 0.6f );
		NextPain = 2;
		PlayVoice( PainSound );
	}
	private void SpawnCopy()
	{
		if ( !Level.IsValid() || copies >= 2 + (int)Level.Skill || Destinations is not { Length: > 0 } ) return;
		var player = Scene.GetAll<PlayerController>().FirstOrDefault( p => p.Active );
		if ( ArenaDestination.Find( this, Destinations, player?.GameObject ?? enemy ) is not { } spot
			|| PrefabFile.Load( CopyPrefab ) is not { } prefab ) return;
		var ground = Scene.Trace.Box( ArenaDestination.Hull, spot.Position, spot.Position + Vector3.Down * 256 ).WithTag( "world" ).Run();
		if ( ground.Hit && !ground.StartedSolid ) spot.Position = ground.EndPosition;
		var actor = GameObject.Clone( prefab, spot );
		var child = actor.GetComponent<Guardian>();
		child.Health = child.MaxHealth = 200;
		child.Level = Level;
		child.Wake( enemy );
		copies++;
		Level.TotalMonsters++;
		if ( Networking.IsActive ) actor.NetworkSpawn();
	}

	protected override void ConfigureCorpse( GameObject corpse )
	{
		corpse.AddComponent<TemporaryEffect>().DestroyAfterSeconds = 2;
	}

}

public sealed class GuardianAttack : MonsterAttack { }
