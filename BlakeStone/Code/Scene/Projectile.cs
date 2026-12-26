using Sandbox;
using Sandbox.Npcs;
using System;
using System.Collections.Generic;
using static BlakeStone.Floor;

namespace BlakeStone;

public sealed partial class BlakeWorld
{
	const float Speed = 90 * (7168 / 512) * 1.25f;

	internal sealed class Projectile
	{
		internal BlakeGrip Handle;
		internal PlayerController Holder, User;
		internal GameObject Reflector, Grace;
		internal Vector3 Aim;
		internal bool Paused, Held, Wanted, Launching, Reflected;
		internal float PauseAt;

		internal void RemoveGrip()
		{
			if ( Handle.IsValid() ) Handle.GameObject.Destroy();
			Handle = null;
		}

		internal GameObject Owner, Gun;
		internal Component Target;
		internal AlienShot Alien;
		internal Vector3 Origin, Direction, Position;
		internal float Born, Updated;
		internal int Id;
	}

	readonly List<Projectile> projectiles = [];
	readonly Dictionary<int, SpriteRenderer> flight = [];
	int nextId;

	void Launch( GameObject owner, GameObject gun, Vector3 pos, Vector3 direction, Component target = null, AlienShot alien = default )
	{
		var shot = new Projectile
		{
			Owner = owner,
			Gun = gun,
			Target = target,
			Alien = alien,
			Origin = pos,
			Position = pos,
			Direction = direction,
			Born = Time.Now,
			Updated = Time.Now,
			Id = ++nextId
		};
		projectiles.Add( shot );
		ShowShot( shot.Id, pos, direction, alien.Page, alien.Frames, alien.Tics );
	}

	internal void LaunchAlien( BlakeActor actor, Component target, string name )
	{
		var spec = AlienShot.Get( name );
		if ( spec.Sound >= 0 ) PlayCue( spec.Sound, actor.WorldPosition );
		var origin = actor.Center;
		var aim = AimCenter( target );
		var dir = aim - origin;
		if ( dir.LengthSquared < 1 ) dir = Rotation.FromYaw( actor.Yaw ).Forward;
		if ( actor.Kind == "scanalien" ) origin -= Vector3.Up * (22 * 1.6f / 1.388625f);
		dir = dir.WithZ( aim.z - origin.z );
		if ( dir.LengthSquared == 0 ) dir = Rotation.FromYaw( actor.Yaw ).Forward;
		Launch( actor.GameObject, actor.GameObject, origin, dir.Normal, target, spec );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void ShowShot( int id, Vector3 pos, Vector3 direction, int page, int frames, int ticks )
	{
		if ( Application.IsHeadless ) return;
		flight[id] = Animate( pos, direction, page == 0 ? 695 : page, -frames, ticks );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void EndShot( int id, Vector3 pos, int page, int frames, int ticks )
	{
		if ( !flight.Remove( id, out var sprite ) ) return;
		if ( sprite.IsValid() ) sprite.GameObject.Destroy();
		if ( page != 0 ) Animate( pos, default, page + frames, frames, ticks );
		else Animate( pos, default, 697, 5, 3 + Game.Random.Int( 0, 7 ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Flash( Vector3 pos )
	{
		if ( !Application.IsHeadless ) Animate( pos, default, 441, 4, 5 );
	}

	SpriteRenderer Animate( Vector3 pos, Vector3 direction, int page, int frames, int ticks )
	{
		var go = new GameObject( GameObject, true, "Projectile effect" ) { WorldPosition = pos };
		go.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		float size = frames <= 0 ? 37.5f : 40;
		var sprite = Billboard( go, size, size );
		sprite.Sprite = Image( page );
		go.AddComponent<ProjectileEffect>().Begin( this, sprite, direction * (frames < 0 ? AlienShot.Speed : Speed), page, frames, ticks );
		return sprite;
	}

	internal bool IsWallAtTile( int x, int y )
	{
		int cell = Areas.Tile( x, y );
		if ( cell is >= 88 and <= 105 )
		{
			foreach ( var door in Doors )
				if ( door.IsValid() && door.X == x && door.Y == y ) return !door.Open;
			return true;
		}
		return cell is >= 1 and <= 105;
	}

	internal void Blast( BlakeActor actor, GameObject source, int amount, bool flash )
	{
		var shot = new Projectile { Owner = source.IsValid() ? source : actor.GameObject, Gun = actor.GameObject };
		Splash( shot, actor.WorldPosition, amount, flash );
		if ( flash ) Flash( actor.WorldPosition );
	}

	void Splash( Projectile shot, Vector3 pos, int fixedDamage = 0, bool showFlash = true )
	{
		var relative = pos - WorldPosition;
		int cx = Cell( relative.x ), cy = Cell( relative.y ), amount = fixedDamage != 0 ? fixedDamage : 50 + (ByteRoll() >> 1);
		// The original flood visits the reachable part of the whole 5 by 5 box.
		Span<int> queue = stackalloc int[25];
		int visited = 1 << 12, tail = 1;
		queue[0] = 12;
		ReadOnlySpan<int> offsets = [1, -1, 5, -5];
		for ( int head = 0; head < tail; head++ )
		{
			int i = queue[head];
			foreach ( int offset in offsets )
			{
				int n = i + offset;
				if ( (uint)n >= 25 || Math.Abs( n % 5 - i % 5 ) > 1 || (visited & 1 << n) != 0 ) continue;
				if ( Portable )
				{
					Vector3 Sample( int v ) => new( (cx + v % 5 - 1.5f) * Tile, (cy + v / 5 - 1.5f) * Tile, pos.z + 32 );
					var wall = Scene.Trace.Ray( Sample( i ), Sample( n ) ).WithTag( "world" ).Run();
					if ( wall.Hit || wall.StartedSolid ) continue;
				}
				else if ( IsWallAtTile( cx + n % 5 - 2, cy + n / 5 - 2 ) ) continue;
				visited |= 1 << n;
				queue[tail++] = n;
			}
		}
		bool Reached( Vector3 point )
		{
			if ( point.Distance( pos ) > 3 * Tile ) return false;
			var loc = point - WorldPosition;
			int tx = Cell( loc.x ) - cx + 2, ty = Cell( loc.y ) - cy + 2;
			return (uint)tx < 5 && (uint)ty < 5 && (visited & 1 << (ty * 5 + tx)) != 0;
		}
		if ( fixedDamage > 0 )
			foreach ( var player in Scene.GetAllComponents<PlayerController>() )
			{
				if ( player.GetComponentInParent<IDamageable>() is not { Health: > 0 } victim || !Reached( player.WorldPosition ) ) continue;
				var center = player.WorldPosition + Vector3.Up * player.BodyHeight / 2;
				Damage( shot, victim, amount, pos, "blast" );
				if ( showFlash ) Flash( center );
			}
		foreach ( var actor in Actors )
		{
			if ( !actor.IsValid() || !actor.Shootable || actor.GameObject == shot.Gun || !Reached( actor.WorldPosition ) ) continue;
			var center = actor.Center;
			Damage( shot, actor, amount, pos, "blast" );
			if ( showFlash ) Flash( center );
		}
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
		{
			if ( npc is BlakeNpcTarget || npc.Health <= 0 || !Reached( npc.WorldPosition ) ) continue;
			var center = npc.GameObject.GetBounds().Center;
			Damage( shot, npc, amount, pos, "blast" );
			if ( showFlash ) Flash( center );
		}
		// Physics returns parts. Lua visits a vehicle once, even with multiple colliders.
		HashSet<GameObject> damaged = null;
		foreach ( var part in Scene.FindInPhysics( new Sandbox.Sphere( pos, 3 * Tile ) ) )
		{
			var root = VehicleRoot( part );
			if ( !root.IsValid() || root == shot.Gun || root.GetComponent<BaseNpc>().IsValid() ||
				!Reached( root.WorldPosition ) || VehicleReceiver( root, part ) is not { Health: > 0 } vehicle ) continue;
			damaged ??= [];
			if ( !damaged.Add( root ) ) continue;
			var center = root.GetBounds().Center;
			Damage( shot, vehicle, amount, pos, "blast" );
			if ( showFlash ) Flash( center );
		}
	}

	static void Damage( Projectile shot, IDamageable victim, int amount, Vector3 pos, string tag )
	{
		var hit = new DamageInfo( amount, shot.Owner, shot.Gun.IsValid() ? shot.Gun : shot.Owner ) { Position = pos };
		hit.Tags.Add( tag );
		victim.OnDamage( hit );
	}

	IDamageable DirectHit( GameObject owner, Vector3 pos )
	{
		static bool Near( Vector3 d ) => d.LengthSquared <= 72 * 72 && MathF.Abs( d.x ) < 72 && MathF.Abs( d.y ) < 72 && MathF.Abs( d.z ) < 64;
		foreach ( var actor in Actors )
			if ( actor.IsValid() && actor.Shootable && actor.GameObject != owner && Near( actor.Center - pos ) ) return actor;
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
			if ( p.GameObject != owner && p.GetComponentInParent<IDamageable>() is { Health: > 0 } victim &&
				Near( p.WorldPosition + Vector3.Up * p.BodyHeight / 2 - pos ) ) return victim;
		foreach ( var npc in Scene.GetAllComponents<BaseNpc>() )
			if ( npc is not BlakeNpcTarget && npc.GameObject != owner && npc.Health > 0 && Near( npc.GameObject.GetBounds().Center - pos ) ) return npc;
		foreach ( var part in Scene.FindInPhysics( new Sandbox.Sphere( pos, 72 ) ) )
		{
			var root = VehicleRoot( part );
			if ( root.IsValid() && root != owner && Near( root.GetBounds().Center - pos ) &&
				VehicleReceiver( root, part ) is { Health: > 0 } vehicle ) return vehicle;
		}
		return null;
	}

	void StepProjectiles()
	{
		if ( projectiles.Count == 0 ) return;
		UpdatePulls();
		for ( int i = projectiles.Count - 1; i >= 0; i-- )
		{
			var g = projectiles[i];
			bool alien = g.Alien.Page != 0;
			if ( alien && ServiceGrab( g, out bool ended ) )
			{
				if ( ended )
				{
					g.RemoveGrip();
					EndShot( g.Id, g.Position, g.Alien.Page, g.Alien.Frames, g.Alien.ImpactTics );
					projectiles.RemoveAt( i );
				}
				continue;
			}
			if ( g.Grace.IsValid() && !g.Grace.GetBounds().Contains( g.Position ) ) g.Grace = null;
			var pos = g.Position + g.Direction * ((alien ? AlienShot.Speed : Speed) * (Time.Now - g.Updated));
			g.Updated = Time.Now;
			var rel = pos - WorldPosition;
			int x = Cell( rel.x ), y = Cell( rel.y );
			bool blocked = !Portable && rel.z >= -4 && rel.z < Height && Areas.Tile( x, y ) is >= 1 and < 88 and not (15 or 18 or 21 or 32 or 45 or 57)
				&& Level.GetCell( Areas.Map.Entities, x, y ) != 98;
			var tr = Scene.Trace.Ray( g.Position, pos ).WithTag( "world" ).Run();
			if ( tr.Hit ) pos = tr.EndPosition;
			bool expired = Time.Now - g.Born > 6;
			if ( alien && !expired && !blocked && !tr.Hit )
			{
				var p = g.Target;
				var delta = p.IsValid() ? AimCenter( p ) - pos : default;
				var target = g.Reflected ? ReflectedTarget( g, pos ) :
					p.IsValid() && p.GameObject != g.Grace && AlienShot.Contact( delta.x, delta.y, delta.z ) ?
					p.GetComponentInParent<IDamageable>() : null;
				if ( target == null )
				{
					if ( g.Handle.IsValid() )
					{
						g.Handle.WorldPosition = pos;
						g.Handle.Body.Velocity = Vector3.Zero;
					}
					g.Position = pos;
					continue;
				}
				int amount = g.Alien.Damage( ByteRoll(), Skill == 0 );
				var source = !g.Reflected ? g.Owner : g.Reflector.IsValid() ? g.Reflector : GameObject;
				if ( amount > 0 && source.IsValid() )
					target.OnDamage( new DamageInfo( amount, source, source ) { Position = pos } );
			}
			else if ( !alien && !expired && !blocked && !tr.Hit && Distance( g.Origin - WorldPosition, rel ) < 8 )
			{
				if ( !g.Owner.IsValid() || DirectHit( g.Owner, pos ) is not { } victim )
				{
					g.Position = pos;
					continue;
				}
				MakeNoise( g.Owner.WorldPosition );
				int damage = 40 + (ByteRoll() >> 1);
				Damage( g, victim, Skill == 0 ? damage >> 2 : damage, pos, "bullet" );
			}
			if ( !alien && !expired ) Splash( g, pos );
			g.RemoveGrip();
			EndShot( g.Id, pos, g.Alien.Page, g.Alien.Frames, g.Alien.ImpactTics );
			projectiles.RemoveAt( i );
		}
	}
}

public sealed class ProjectileEffect : Component
{
	BlakeWorld world;
	SpriteRenderer image;
	Vector3 start, velocity;
	int first, count, tics, page;
	float born, offset;
	BlakeGrip grip;

	internal void Adjust( BlakeGrip handle, Vector3 pos, Vector3 direction, float age )
	{
		grip = handle;
		offset = age;
		born = Time.Now;
		start = WorldPosition = pos;
		velocity = direction * AlienShot.Speed;
	}
	internal void Begin( BlakeWorld owner, SpriteRenderer sprite, Vector3 speed, int index, int frames, int delay )
	{
		world = owner; image = sprite; velocity = speed; first = page = index; count = frames; tics = delay;
		start = WorldPosition;
		born = Time.Now;
	}
	protected override void OnUpdate()
	{
		if ( grip.IsValid() ) { WorldPosition = grip.WorldPosition; return; }
		float elapsed = Time.Now - born;
		int next;
		if ( count < 0 )
		{
			WorldPosition = start + velocity * elapsed;
			next = first + (int)((elapsed + offset) * 70 / tics) % -count;
		}
		else if ( count == 0 )
		{
			WorldPosition = start + velocity * elapsed;
			ReadOnlySpan<int> shapes = [695, 695, 694, 693, 694, 694, 695, 696];
			next = shapes[Math.Clamp( (int)(velocity.Length * elapsed / Tile), 0, 7 )];
		}
		else
		{
			int index = (int)(elapsed * 70 / tics);
			if ( index >= count ) { GameObject.Destroy(); return; }
			next = first + index;
		}
		if ( next == page ) return;
		page = next;
		image.Sprite = world.Image( page );
	}
}
