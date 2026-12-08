namespace GoldSrc.HalfLife;

public sealed class XenTree : Component, Component.ITriggerListener, Component.ICollisionListener, Component.IDamageable
{
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public BoxCollider Reach { get; set; }
	[Property] public string Idle { get; set; }
	[Property] public string Attack { get; set; }
	[Property] public float ImpactTime { get; set; }
	[Property] public float Duration { get; set; }

	private readonly record struct Motion( bool Attacking, float Rate );
	[Sync( SyncFlags.FromHost ), Change( nameof( Animate ) )] Motion State { get; set; }
	TimeSince _elapsed;
	bool _struck;

	internal static void Configure( GameObject root, SkinnedModelRenderer renderer, ModelLoader loader )
	{
		var idle = loader.Sequences.FirstOrDefault( s => s.Description.Activity == 1 );
		var attack = loader.Sequences.FirstOrDefault( s => s.Description.Activity == 30 );
		if ( idle is null || attack is null || !attack.Events.Any( e => e.Index == 1 ) ) return;
		var volume = root.AddComponent<BoxCollider>();
		volume.Static = true;
		volume.IsTrigger = true;
		volume.Center = Vector3.Forward * 64 + Vector3.Up * 64;
		volume.Scale = new Vector3( 48, 48, 128 );
		var tree = root.AddComponent<XenTree>();
		tree.Renderer = renderer;
		tree.Reach = volume;
		tree.Idle = idle.Name;
		tree.Attack = attack.Name;
		tree.ImpactTime = attack.Events.First( e => e.Index == 1 ).Frame / attack.Description.Fps;
		tree.Duration = attack.Duration;
	}

	protected override void OnStart()
	{
		if ( Networking.IsHost ) State = new( false, Game.Random.Float( 0.7f, 1.4f ) );
		else Animate( default, State );
	}

	void Animate( Motion previous, Motion current )
	{
		if ( !Renderer.IsValid() || current.Rate == 0 ) return;
		Renderer.Sequence.Name = current.Attacking ? Attack : Idle;
		Renderer.Sequence.Looping = !current.Attacking;
		Renderer.PlaybackRate = current.Rate;
	}

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( other.IsValid() ) Touch( other.GameObject );
	}

	void ICollisionListener.OnCollisionStart( Collision collision ) => Touch( collision.Other.GameObject );

	void Touch( GameObject other )
	{
		if ( Networking.IsHost && !State.Attacking && CanTouch( other ) ) Swing();
	}

	static bool CanTouch( GameObject other ) => other.IsValid() && !other.GetComponentInParent<Gonarch>().IsValid() &&
		(other.GetComponentInParent<PlayerController>().IsValid() || other.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid() ||
		 other.GetComponentInParent<Rigidbody>().IsValid());

	void IDamageable.OnDamage( in DamageInfo damage ) => Swing();

	void Swing()
	{
		if ( !Networking.IsHost || State.Attacking ) return;
		_elapsed = 0;
		_struck = false;
		State = new( true, Game.Random.Float( 1, 1.4f ) );
		SoundVariant( "zombie/claw_miss" );
	}

	void SoundVariant( string name )
	{
		if ( Sandbox.Mounting.Directory.Get( "hl1" ) is HalfLifeMount mount ) mount.NpcAudio.Emit( name, WorldPosition );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || !State.Attacking || !Reach.IsValid() ) return;
		var time = (float)_elapsed * State.Rate;
		if ( !_struck && time >= ImpactTime )
		{
			_struck = true;
			Strike();
		}
		if ( time < Duration ) return;
		State = new( false, Game.Random.Float( 0.6f, 1.4f ) );
		if ( Reach.Touching.Any( c => c.IsValid() && CanTouch( c.GameObject ) ) ) Swing();
	}

	void Strike()
	{
		if ( !Renderer.IsValid() ) return;
		var hit = false;
		var push = Renderer.WorldRotation.Forward * 100;
		var actors = Scene.FindInPhysics( Reach.GetWorldBounds() )
			.Select( go => (Component)go.GetComponentInParent<PlayerController>() ?? go.GetComponentInParent<Sandbox.Npcs.BaseNpc>() )
			.Where( actor => actor.IsValid() ).Distinct().Take( 8 ).ToArray();
		foreach ( var actor in actors )
		{
			if ( !actor.IsValid() || actor.GameObject.GetComponent<IDamageable>() is not { } victim ) continue;
			var damage = new DamageInfo { Attacker = GameObject, Weapon = GameObject, Origin = WorldPosition, Position = actor.WorldPosition, Damage = 25 };
			damage.Tags.Add( "slash" );
			damage.Tags.Add( "crush" );
			victim.OnDamage( damage );
			if ( actor is PlayerController player && player.IsValid() ) Npc.PunchPlayer( player, push, new Angles( 15, 0, 0 ) );
			else if ( actor.IsValid() ) Npc.PushVictim( actor, push );
			hit = true;
		}
		if ( hit ) SoundVariant( "zombie/claw_strike" );
	}
}
