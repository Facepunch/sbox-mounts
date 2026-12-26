using Sandbox;
using System;
using System.Collections.Generic;
using System.Linq;

namespace ShadowsOfTheEmpire;

public sealed partial class EchoEncounter
{
	// Nominal 50 Hz flame travel with drag, plus its final overlap radius.
	internal static float FlameReach
	{
		get
		{
			var flame = Spec( 0 );
			float ticks = flame.Duration / .02f - 1;
			float travel = 20 * .02f * (1 - MathF.Pow( flame.Drag, ticks )) / (1 - flame.Drag);
			return Unit * (travel + flame.Size * 2.5f * MathF.Pow( 1 + flame.Growth * .02f, ticks ));
		}
	}

	// 739558, rows 0..7. Family selects the DATA04 twelve-slot ring.
	// A second lifetime (0x40) starts the expanding phase on contact or timeout.
	readonly record struct Effect( int Family, float Size, float Drag, float Growth, float Duration,
		float Flight, float Damage, int Flags );
	static Effect Spec( int type ) => type switch
	{
		0 => new( 1, .8f, .94f, 1.01f, .8f, 0, 5, 0x2037 ),
		1 => new( 4, .1f, 1, 5.2f, 2, 0, 0, 0x2082 ),
		2 => new( 4, .2f, 1, 5.2f, 2, 0, 0, 0x2002 ),
		3 => new( 4, .3f, 1, 5.2f, 2, 0, 0, 0x2002 ),
		4 => new( 2, .4f, 1, 2.7f, 2.2f, 2.5f, 20, 0x286d ),
		5 => new( 2, .2f, 1, 2.9f, 2.2f, 2.5f, 0, 0x2041 ),
		6 => new( 3, .4f, 1, 8, .2f, .7f, 12, 0x2065 ),
		22 => new( 1, 1.6f, .94f, 1.01f, .8f, 0, .25f, 0xa037 ),
		25 => new( 3, .4f, 1, 8, .2f, .7f, .4f, 0x2065 ),
		37 => new( 3, 2, 1, 8, .2f, .7f, .5f, 0xa065 ),
		7 => new( 0, 1.5f, 1, 3.2f, .4f, 0, 2, 0x6016 ),
		_ => throw new ArgumentOutOfRangeException()
	};

	struct Projectile
	{
		internal ModelRenderer Visual;
		internal GameObject Owner;
		internal Component Target;
		internal Guid DirectHull;
		internal SoundHandle Motor;
		internal Vector3 Velocity, Position, Axis;
		internal float Life, Size, ForwardSpeed;
		internal double EffectRemainder;
		internal int Type, Flags;
		internal bool First, NpcShot, FettMissile;
		internal void Release()
		{
			Motor?.Stop();
			if ( Visual.IsValid() ) Visual.Enabled = false;
			this = new Projectile { Visual = Visual };
		}
	}

	Projectile[] projectiles;
	int[] next;
	WeaponBank weapons;
	HashSet<IDamageable> victims;
	const int Missile = 8;
	const int Pulse = 6;
	const int MissileBurst = 9;
	const int MissileStart = 5 * 12;
	const float Unit = PcMeshes.Scale;

	ref Projectile Allocate( int index, GameObject owner, Vector3 origin )
	{
		ref var shot = ref projectiles[index];
		shot.Release();
		if ( !shot.Visual.IsValid() )
		{
			var obj = new GameObject( true, index >= MissileStart ? "SOTE seeker" : "SOTE effect" ) { Parent = GameObject };
			shot.Visual = obj.AddComponent<ModelRenderer>();
		}
		shot.Owner = owner;
		shot.NpcShot = owner.IsValid() && owner.GetComponent<Sandbox.Npcs.BaseCombatNpc>().IsValid();
		shot.Position = origin;
		shot.Visual.WorldPosition = origin;
		shot.Visual.Enabled = true;
		return ref shot;
	}

	void Emit( int type, GameObject owner, Vector3 origin, Vector3 velocity, Vector3 axis, float forwardSpeed = 0, Guid directHull = default )
	{
		var spec = Spec( type );
		int index = spec.Family * 12 + next[spec.Family];
		next[spec.Family] = (next[spec.Family] + 1) % 12;
		ref var p = ref Allocate( index, owner, origin );
		p.Type = type;
		p.DirectHull = directHull;
		p.Life = spec.Flight > 0 ? spec.Flight : spec.Duration;
		p.Flags = spec.Flags;
		p.Velocity = velocity;
		p.ForwardSpeed = forwardSpeed;
		p.Axis = axis;
		p.Size = spec.Size;
		p.First = true;
		RenderEffect( ref p, spec );
	}

	void BindEffects( WeaponBank bank )
	{
		if ( weapons != bank )
		{
			ClearSpecials();
			weapons = bank;
			projectiles = new Projectile[MissileStart + 20];
			next = new int[5];
			victims = new();
		}
	}

	internal void HunterFlame( WeaponBank bank, GameObject owner, Vector3 origin, Vector3 direction )
	{
		BindEffects( bank );
		Emit( 25, owner, origin, VaryVelocity( direction, 40 ), direction );
	}

	Vector3 VaryVelocity( Vector3 direction, float speed )
	{
		float Vary() => .85f + Roll() * .3f;
		return new Vector3( direction.x * Vary(), direction.y * Vary(), direction.z * Vary() )
			* (speed * Unit * (.95f + Roll() * .1f));
	}

	internal (Vector3 Velocity, float Forward, Component Target) Special( WeaponBank bank, int mode,
		GameObject owner, Vector3 origin, Vector3 direction )
	{
		float forward = mode == 4 ? 0 : LaunchSpeed( owner );
		var target = mode == 3 ? MissileTarget( owner, origin, direction ) : null;
		Vector3 velocity = default;
		if ( mode is 1 or 2 or 5 )
		{
			float speed = mode == 1 ? 40 : mode == 2 ? 20 : 70;
			velocity = VaryVelocity( direction, speed );
		}
		LaunchSpecial( bank, mode, owner, origin, direction, velocity, forward, target );
		return (velocity, forward, target);
	}

	internal void LaunchSpecial( WeaponBank bank, int mode, GameObject owner, Vector3 origin,
		Vector3 direction, Vector3 velocity, float forward, Component target )
	{
		if ( mode == 3 )
		{
			LaunchMissile( bank, owner, origin, direction, forward, target, false );
			return;
		}
		BindEffects( bank );
		if ( mode == 4 )
		{
			for ( int type = 1; type <= 3; type++ ) Emit( type, owner, origin, default, direction );
			return;
		}
		Emit( mode == 1 ? Pulse : mode == 2 ? 0 : 4, owner, origin, velocity, direction, forward );
		// 447BB3 and 447BD4 pass the same velocity vector to both effects.
		if ( mode == 5 ) Emit( 5, owner, origin, velocity, direction, forward );
	}

	internal void LaunchMissile( WeaponBank bank, GameObject owner, Vector3 origin,
		Vector3 direction, float forward, Component target, bool fett )
	{
		BindEffects( bank );
		// 440210 takes the first inactive Misl slot, including after wrap.
		int slot = MissileStart;
		while ( slot < projectiles.Length && projectiles[slot].Life > 0 ) slot++;
		if ( slot == projectiles.Length ) return;
		ref var p = ref Allocate( slot, owner, origin );
		p.Type = Missile;
		// 45F624 calls 440210 with type 5. 44044A sets its lifetime.
		p.FettMissile = fett;
		p.Life = fett ? 2.5f : 5;
		p.Velocity = direction;
		p.ForwardSpeed = forward;
		p.Target = target;
		p.Visual.Model = weapons.Seeker;
		p.Visual.WorldScale = Vector3.One;
		p.Visual.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( -90 );
		if ( bank.Audio[3] != null ) p.Motor = Sound.Play( bank.Audio[3], origin );
		if ( p.Motor != null ) WeaponAudio.Motor( p.Motor, p.Life, false );
	}

	void MissileStep( ref Projectile p, float dt )
	{
		// 44085F, 440A9F. Fett homes after .4s with a 3/s yaw gain.
		if ( (p.FettMissile || p.NpcShot) && ImperialTargets.Ignored( p.Target ) ) p.Target = null;
		bool locked = p.Life <= (p.FettMissile ? 2.1f : 4.5f) && p.Target.IsValid() && p.Target is IDamageable { Health: > 0 };
		var d = p.Velocity;
		if ( locked )
		{
			var point = p.FettMissile && p.Target.GetComponent<PlayerController>().IsValid()
				? p.Target.WorldPosition : p.Target.GameObject.GetBounds().Center;
			var desired = (point - p.Position).Normal;
			var side = new Vector3( d.y, -d.x, 0 ).Normal;
			var up = Vector3.Cross( side, d ).Normal;
			float yaw = d.x * desired.y - d.y * desired.x;
			d = (d + up * (2 * dt * (desired.z - d.z)) - side * (3 * dt * yaw)).Normal;
			p.Velocity = d;
		}
		if ( p.Motor != null )
		{
			p.Motor.Position = p.Position;
			WeaponAudio.Motor( p.Motor, p.Life, locked );
		}
		var trace = TracePath( p, p.Position + d * (((p.FettMissile ? 50 : 40) * Unit + p.ForwardSpeed) * dt) );
		p.Position = trace.EndPosition;
		p.Visual.WorldPosition = p.Position;
		p.Visual.WorldRotation = Rotation.LookAt( d ) * Rotation.FromYaw( -90 );
		if ( !trace.Hit && p.Life > 0 ) return;
		if ( trace.Hit )
		{
			// 440F56 and 440F87..440FC3, 4C3F74. Player and picker shots
			// keep 100. Fett's direct damage is 30. Both blasts use 0x60.
			bool seeker = !p.FettMissile && !p.NpcShot;
			var hull = seeker && trace.GameObject.IsValid()
				? ArmorSource.Hull( trace.GameObject.GetComponentInParent<IDamageable>() ) : default;
			Impact( p.Owner, trace.GameObject, trace.StartPosition, p.Position, p.FettMissile ? 30 : 100, true, seeker );
			Emit( 7, p.Owner, p.Position, default, trace.Normal, directHull: hull );
			SurfaceImpact( p.Position, trace.Normal, trace.Surface );
		}
		if ( weapons.Audio[7] != null ) Sound.Play( weapons.Audio[7], p.Position );
		// 440670 retains the missile for the final tenth of a second.
		p.Motor?.Stop();
		p.Motor = null;
		p.Target = null;
		p.Owner = null;
		p.Type = MissileBurst;
		p.Life = .1f;
		if ( trace.Hit && trace.Normal.LengthSquared > 0 )
			p.Visual.WorldRotation = Rotation.LookAt( trace.Normal ) * Rotation.FromYaw( -90 );
		RenderBurst( ref p );
	}

	static void RenderBurst( ref Projectile p )
	{
		// 441438 scales the two axes perpendicular to local Y.
		float width = 20 + 30 * (1 - p.Life * 10);
		p.Visual.WorldScale = new Vector3( width, .1f, width );
	}

	SceneTraceResult TracePath( in Projectile p, Vector3 end )
	{
		var ray = Scene.Trace.Ray( p.Position, end ).UseHitboxes();
		if ( p.Owner.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( p.Owner );
		return ray.Run();
	}

	void RenderEffect( ref Projectile p, Effect spec )
	{
		var frames = spec.Family == 0 ? Impacts : weapons.Effects[spec.Family];
		var normal = p.Axis;
		if ( (p.Flags & 32) != 0 && Scene.Camera.IsValid() )
			normal = (Scene.Camera.WorldPosition - p.Position).Normal;
		p.Visual.Enabled = (p.Flags & 0x4000) == 0;
		p.Visual.Model = frames[(int)(p.Life / .05f) % frames.Length];
		p.Visual.WorldPosition = p.Position;
		p.Visual.WorldScale = Vector3.One * p.Size;
		if ( normal.LengthSquared > 0 ) p.Visual.WorldRotation = Rotation.LookAt( normal ) * Rotation.FromYaw( -90 );
	}

	void Area( in Projectile p, Effect spec )
	{
		if ( !Networking.IsHost ) return;
		bool freeze = (p.Flags & 128) != 0;
		float radius = p.Size * 2.5f;
		if ( !freeze ) radius = Math.Min( radius, (p.Flags & 0x8000) != 0 ? 10 : 100 );
		victims.Clear();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( p.Position, radius * Unit ) ) )
		{
			if ( !obj.IsValid() || obj.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim ||
				victim is not Component target || target is SewerShot || !victims.Add( victim ) ) continue;
			if ( p.DirectHull != Guid.Empty && ArmorSource.Hull( victim ) == p.DirectHull ) continue;
			// Humn 44ED4D ignores shot bit 0x40 (these blasts send 0x60).
			if ( target.GameObject == p.Owner || (!p.NpcShot && p.Type is not (22 or 25) && target.GetComponentInParent<PlayerController>().IsValid()) ) continue;
			// Trop 4A3B7B–4A3BC7 checks world cover even without the effect's 0x10 flag.
			// Trace from the receiver so a blast on a wall can reach its exposed side.
			if ( !freeze && p.Type != 25 && target is EchoCombat )
			{
				var cover = Scene.Trace.Ray( target.WorldPosition + Vector3.Up * (3 * Unit), p.Position )
					.IgnoreGameObjectHierarchy( target.GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
				if ( cover.StartedSolid || cover.Hit && cover.Fraction < 1 ) continue;
			}
			var point = target.GameObject.GetBounds().Center;
			if ( (p.Flags & 16) != 0 )
			{
				var trace = TracePath( p, point );
				if ( trace.Hit && trace.GameObject?.GetComponentInParent<IDamageable>() != victim ) continue;
			}
			if ( freeze )
			{
				bool applied = target is TrainEnemy guard ? guard.Freeze() :
					target is EchoCombat troop ? troop.Freeze() :
					target is SewerPart part ? part.Freeze() :
					target is SewerSwimmer swimmer ? swimmer.Freeze() :
					target is Sandbox.Npcs.BaseNpc npc && FootStun.Apply( npc );
				if ( applied )
				{
					var normal = (p.Position - point).Normal;
					SurfaceImpact( point, normal );
					if ( p.Owner.IsValid() && p.Owner.Network.Active ) ShowStunHit( p.Owner, point, normal );
				}
				continue;
			}
			Impact( p.Owner, target.GameObject, p.Position, point, spec.Damage, true );
		}
		victims.Clear();
	}

	// The host alone knows whether a restraint took effect. Replay only its spark.
	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowStunHit( GameObject shooter, Vector3 point, Vector3 normal )
	{
		if ( Networking.IsHost || !shooter.IsValid() ) return;
		shooter.Scene.GetAllComponents<EchoEncounter>().FirstOrDefault()?.SurfaceImpact( point, normal );
	}

	static void Expand( ref Projectile p, Effect spec )
	{
		p.Flags = (p.Flags & ~65) | 2;
		p.Life = spec.Duration;
	}

	// 496A09–496A57 bounds the normal PC update to 20–125 ms. A faster
	// host must not award extra overlap checks, growth or drag steps.
	internal static double EffectDelta( ref double remainder, float delta )
	{
		remainder += delta;
		if ( remainder < .02f ) return 0;
		if ( delta < .02f )
		{
			remainder = Math.Max( 0, remainder - .02 );
			return .02;
		}
		double step = Math.Clamp( remainder, .02, .125 );
		remainder = 0;
		return step;
	}

	bool StepSpecials()
	{
		if ( weapons == null ) return false;
		if ( weapons.Retired ) { ClearSpecials(); return false; }
		bool live = false;
		for ( int i = 0; i < projectiles.Length; i++ )
		{
			ref var p = ref projectiles[i];
			if ( p.Life <= 0 ) continue;
			live = true;
			double delta = p.Type is >= 0 and <= Missile or 22 or 37 ? EffectDelta( ref p.EffectRemainder, Time.Delta ) : Time.Delta;
			if ( delta == 0 ) continue;
			p.Life = (float)(p.Life - delta);
			if ( p.Type == Missile ) { MissileStep( ref p, (float)delta ); continue; }
			if ( p.Type == MissileBurst )
			{
				if ( p.Life <= 0 ) p.Release();
				else RenderBurst( ref p );
				continue;
			}
			var spec = Spec( p.Type );
			if ( p.Life <= 0 )
			{
				if ( (p.Flags & 64) != 0 ) Expand( ref p, spec );
				else p.Release();
				continue;
			}
			if ( !p.First )
			{
				if ( (p.Flags & 2) != 0 )
				{
					// 48C9CF keeps the expansion product at extended precision until storage.
					float size = p.Type != 25 ? (float)(p.Size * (1 + spec.Growth * delta))
						: p.Size * (1 + spec.Growth * (float)delta);
					p.Size = Math.Clamp( size, .001f, 2000 );
				}
				if ( (p.Flags & 1) != 0 )
				{
					// Apply flame drag only to its own velocity. Inherited speed lasts until contact.
					var velocity = p.Velocity + p.Axis * p.ForwardSpeed;
					var hit = TracePath( p, p.Position + velocity * (float)delta );
					p.Velocity *= spec.Drag;
					p.Position = hit.EndPosition;
					if ( hit.Hit )
					{
						p.Flags &= ~1;
						if ( (p.Flags & 64) != 0 ) Expand( ref p, spec );
						if ( p.Type != 5 ) SurfaceImpact( p.Position, hit.Normal, hit.Surface );
					}
				}
			}
			p.First = false;
			if ( (p.Flags & 132) != 0 ) Area( p, spec );
			RenderEffect( ref p, spec );
		}
		return live;
	}

	void ClearSpecials()
	{
		if ( projectiles == null ) return;
		foreach ( ref var p in projectiles.AsSpan() )
		{
			p.Motor?.Stop();
			if ( p.Visual.IsValid() ) p.Visual.GameObject.Destroy();
		}
		projectiles = null;
		victims = null;
		next = null;
		weapons = null;
	}
}
