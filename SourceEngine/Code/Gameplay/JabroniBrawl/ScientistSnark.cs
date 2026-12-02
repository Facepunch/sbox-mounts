using System;
using Sandbox.Npcs;

namespace Source1.JabroniBrawl;

[Hide]
public sealed class ScientistSnark : Projectile, Component.IDamageable
{
	internal const string ModelName = "models/sci_squeak.mdl";
	const float BiteDamage = 15;
	const float PopDamage = 5;
	const float HuntRange = 512;
	const float HuntSpeed = 300;
	const float Bounce = 0.5f;
	internal static readonly BBox Hull = new( new Vector3( -4, -4, 0 ), new Vector3( 4, 4, 8 ) );

	[Sync( SyncFlags.FromHost )] public float Health { get; private set; } = 2;
	[Sync( SyncFlags.FromHost )] bool Grounded { get; set; }
	public float MaxHealth => 2;

	bool _touched;
	bool _submerged;
	bool _popping;
	TimeUntil _nextHunt;
	TimeUntil _nextBite;
	TimeUntil _nextSqueak;
	GameObject _enemy;
	Vector3 _heading;
	Vector3 _previousPosition;
	AnimationPlayer _animation;

	protected override float Lifetime => float.PositiveInfinity;
	protected override float Gravity => Grounded || _submerged ? 0 : 400;
	protected internal override BlastMode Blast => BlastMode.Traced;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Hull );

	protected override void OnStart()
	{
		base.OnStart();
		if ( !Networking.IsHost ) return;
		_previousPosition = WorldPosition;
		var collider = GameObject.AddComponent<BoxCollider>();
		collider.Scale = Hull.Size;
		collider.Center = Hull.Center;
		collider.Static = true;
		GameObject.Network.Refresh( collider );
	}

	protected override bool Simulate()
	{
		if ( WorldPosition.z < -16384 && Velocity.z < 0 )
		{
			GameObject.Destroy();
			return false;
		}

		if ( _nextHunt > 0 ) return true;
		_nextHunt = 0.1f;
		_submerged = SourceWaterMap.IsUnderwater( Scene, WorldPosition + Vector3.Up * 4 );
		if ( _submerged ) Velocity = Velocity * 0.9f + Vector3.Up * 8;
		if ( !_touched ) return true;

		if ( Npcs.HealthOf( _enemy ) is not { Health: > 0 } ) _enemy = FindEnemy();
		if ( _enemy.IsValid() )
		{
			var point = Npcs.CapturePoint( _enemy );
			if ( CanSee( _enemy, point ) ) _heading = (point - WorldPosition).Normal;
			Velocity = Velocity * MathF.Min( 50 / (Velocity.Length + 10), 1.2f ) + _heading * HuntSpeed;
		}
		if ( _previousPosition.DistanceSquared( WorldPosition ) < 1 )
			Velocity = new Vector3( Game.Random.Float( -100, 100 ), Game.Random.Float( -100, 100 ), Velocity.z );
		_previousPosition = WorldPosition;

		if ( Grounded )
		{
			var floor = Scene.Trace.Ray( WorldPosition + Vector3.Up, WorldPosition + Vector3.Down * 3 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "trigger", "projectile" ).Run();
			Grounded = floor.Hit && Velocity.z <= 0;
			if ( Grounded ) Velocity = Velocity.WithZ( 0 );
		}
		return true;
	}

	GameObject FindEnemy()
	{
		GameObject closest = null;
		var distance = HuntRange * HuntRange;
		foreach ( var actor in Scene.GetAllComponents<PlayerController>().Select( x => x.GameObject )
			.Concat( Scene.GetAllComponents<BaseNpc>().Select( x => x.GameObject ) ) )
		{
			if ( actor == Attacker || Npcs.HealthOf( actor ) is not { Health: > 0 } ) continue;
			var point = Npcs.CapturePoint( actor );
			var squared = point.DistanceSquared( WorldPosition );
			if ( squared >= distance || !CanSee( actor, point ) ) continue;
			closest = actor;
			distance = squared;
		}
		return closest;
	}

	bool CanSee( GameObject actor, Vector3 point )
	{
		var sight = Scene.Trace.Ray( WorldPosition + Vector3.Up * 4, point ).IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger", "projectile" ).UseHitboxes().Run();
		return !sight.StartedSolid && (!sight.Hit || actor.IsDescendant( sight.GameObject ));
	}

	protected override Rotation NextRotation()
	{
		var forward = Velocity.WithZ( 0 );
		return forward.LengthSquared > 1 ? Rotation.LookAt( forward ) : WorldRotation;
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( _popping ) return;
		if ( contact.HasTag( "source1_sky" ) || contact.StartedSolid )
		{
			GameObject.Destroy();
			return;
		}

		_touched = true;
		var approaching = Velocity.Dot( contact.Normal );
		if ( approaching < 0 ) Velocity -= (1 + Bounce) * approaching * contact.Normal;
		WorldPosition += contact.Normal * 0.125f;
		Grounded = contact.Normal.z >= 0.7f && Velocity.z < 30;
		if ( Grounded ) Velocity = Velocity.WithZ( 0 ) * 0.5f;

		if ( _nextBite <= 0 && Bite( contact ) )
		{
			_nextBite = 0.5f;
			Damage += PopDamage;
			Radius = Damage * 2.5f;
			PlaySound( WorldPosition, "Bite" );
		}

		if ( Grounded || _nextSqueak > 0 ) return;
		_nextSqueak = 1.2f;
		PlaySound( WorldPosition, "Bounce" );
	}

	bool Bite( SceneTraceResult contact )
	{
		var actor = (Component)contact.GameObject?.GetComponentInParent<PlayerController>()
			?? contact.GameObject?.GetComponentInParent<BaseNpc>();
		if ( !actor.IsValid() || actor.GameObject == Attacker || Npcs.HealthOf( actor.GameObject ) is not { Health: > 0 } victim ) return false;
		var hit = new DamageInfo( BiteDamage, Attacker, Weapon.IsValid() ? Weapon.GameObject : GameObject )
		{
			Origin = WorldPosition,
			Position = contact.HitPosition
		};
		hit.Tags.Add( "slash" );
		victim.OnDamage( hit );
		return true;
	}

	public void OnDamage( in DamageInfo damage )
	{
		if ( !Networking.IsHost || _popping || damage.Damage <= 0 || damage.Attacker == Attacker
			|| damage.Weapon?.GetComponent<ScientistSnark>() is { } snark && snark.Attacker == Attacker ) return;
		Health = MathF.Max( 0, Health - damage.Damage );
		if ( Health == 0 ) Pop();
	}

	internal void Pop()
	{
		if ( _popping ) return;
		_popping = true;
		Health = 0;
		PlaySound( WorldPosition, "Die" );
		Explode( particle: "blood_impact_red_01", sound: "Weapon_Snark.Gibbed" );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Renderer.IsValid() || !Renderer.Enabled || !Renderer.Model.IsValid() ) return;
		var clip = Grounded ? "run" : "jump";
		_animation ??= new();
		if ( !_animation.Ensure( Renderer, [("run", true), ("jump", false)], clip ) ) return;
		if ( _animation.Current != clip ) _animation.Play( clip );
		_animation.Tick();
	}

	protected override void OnDestroy()
	{
		_animation?.Dispose();
		base.OnDestroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlaySound( Vector3 position, string action )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( "Weapon_Snark." + action, Mount.GameId ) is { } sound )
			Sound.Play( sound, position );
	}
}
