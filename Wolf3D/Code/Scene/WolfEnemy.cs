using System;
using System.Collections.Generic;
using Sandbox;
using static Wolf3D.ClassicMap;
using static Wolf3D.DosWorld;

namespace Wolf3D;

public sealed partial class WolfWorld
{
	[Property] public int ActorKinds { get; set; }
	[Property] public string Planes { get; set; }
	[Property] public List<WolfEnemy> Enemies { get; set; } = [];
	[ConVar( "wolf3d.difficulty" )] public static int Difficulty { get; set; } = 3;
	internal DosWorld Simulation { get; private set; }
	[ConVar( "wolf3d_corpse_cleanup" )] public static bool Cleanup { get; set; }
	bool cleanupEnabled;
	readonly Dictionary<int, SlidingDoor> portals = [];
	readonly Dictionary<Actor, WolfEnemy> actors = [];
	readonly Dictionary<PlayerController, DosWorld.Player> targets = [];
	readonly List<PlayerController> controllers = [];
	readonly Sprite[] sprites = new Sprite[408];
	// Only allocate a second bank when a catalogue actor from the other
	// mount is present. Both sets are bounded by the retail page tables.
	Sprite[] guestSprites;
	SoundEvent[] guestCues;
	readonly SoundEvent[] cues = new SoundEvent[151];

	// Resolve the floor working set once, outside the first damage/animation callback.
	// The engine owns the mounted files. These references live only with the scene.
	void PrepareEncounter()
	{
		LoadHud();
		for ( int i = 0; i < DosWorld.ProfileCount; i++ )
		{
			if ( (ActorKinds & (1 << i)) == 0 ) continue;
			var def = DosWorld.Profile( (DosWorld.Kind)i );
			for ( int page = def.Stand; page <= def.Last; page++ ) Image( page + (Spear && !def.Boss ? 4 : 0) );
		}
		if ( (ActorKinds & (1 << (int)DosWorld.Kind.Fatface)) != 0 )
			for ( int page = 370; page <= 384; page++ ) Image( page );
		int[] ids = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 20, 12, 13, 15, 16, 17, 21, 22, 27, 28, 29, 18, 19, 23, 26, 31, 33, 43, 44, 24, 25, 36, 37, 38, 45, 30, 34, 35, 40, 41, 42];
		foreach ( int id in Spear ? System.Linq.Enumerable.Range( 0, 40 ) : ids ) cues[id] = GameResource.Load<SoundEvent>( $"mount://{MountId}/sounds/{id}.sound" );
		foreach ( int ordinal in Spear ? AdLib.SpearEffects : AdLib.Effects.AsSpan() ) cues[64 + ordinal] = GameResource.Load<SoundEvent>( $"mount://{MountId}/sounds/{64 + ordinal}.sound" );
		if ( Tracers && Graphics.IsAvailable ) PrepareShots();
	}

	internal int Index( Vector3 point )
	{
		var p = point - WorldPosition;
		return Logical( (int)MathF.Floor( p.x / Tile ), (int)MathF.Floor( p.y / Tile ) );
	}

	void StartEnemies()
	{
		Simulation = new DosWorld( ClassicMap.Decode( Planes ), Math.Clamp( Difficulty, 0, 3 ), DateTime.UtcNow.Millisecond / 10, Spear );
		foreach ( var d in Doors ) portals[Index( d.WorldPosition )] = d;
		var placements = new Dictionary<int, WolfEnemy>( Enemies.Count );
		foreach ( var npc in Enemies ) placements.Add( npc.SpawnTile, npc );
		foreach ( var a in Simulation.Actors )
		{
			var npc = placements[a.SpawnTile];
			actors.Add( a, npc );
			npc.Actor = a;
			npc.Publish();
		}
		Simulation.Open = OpenDoor;
		Simulation.Attack = AttackPlayer;
		Simulation.Launch = LaunchAtPlayer;
		Simulation.Voice = Voice;
		StartHearing();
		cleanupEnabled = Cleanup;
	}

	void Voice( Actor a, int cue )
	{
		var npc = actors[a];
		PlayCue( cue, npc.WorldPosition, npc.FromSpear != Spear );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal void PlayCue( int cue, Vector3 position, bool guest = false, WolfGun weapon = null )
	{
		if ( Application.IsHeadless ) return;
		var bank = guest ? guestCues ??= new SoundEvent[cues.Length] : cues;
		var id = guest ? (Spear ? "wolf3d" : "spear") : MountId;
		var effect = bank[cue] ??= GameResource.Load<SoundEvent>( $"mount://{id}/sounds/{cue}.sound" );
		if ( effect == null ) return;
		if ( weapon.IsValid() ) weapon.PlayFireSound( effect, position );
		else Sound.Play( effect, position );
	}

	void OpenDoor( int cell )
	{
		if ( portals.TryGetValue( cell, out var door ) && door.IsValid() ) door.Open();
	}

	void StepEnemies( int elapsed )
	{
		if ( Time.Now >= noiseUntil ) noiseSource = null;
		// Keep physical players for movement, inventory, pickups and map triggers.
		Simulation.IgnorePlayers = Sandbox.Npcs.NpcConVars.NoTarget;
		var players = Simulation.Players;
		players.Clear();
		controllers.Clear();
		foreach ( var p in Scene.GetAllComponents<PlayerController>() )
		{
			var pos = p.WorldPosition - WorldPosition;
			if ( !p.Active || !Portable && (pos.z < -1 || pos.z >= Height || Index( p.WorldPosition ) < 0) ||
				p.GetComponentInParent<IDamageable>() is not { Health: > 0 } ) continue;
			if ( !targets.TryGetValue( p, out var t ) ) targets[p] = t = new();
			t.X = (int)Math.Floor( (64 - pos.x / (double)Tile) * F );
			t.Y = (int)Math.Floor( pos.y / (double)Tile * F );
			t.Running = p.Velocity.WithZ( 0 ).LengthSquared > 250 * 250;
			players.Add( t );
			controllers.Add( p );
		}
		if ( targets.Count != players.Count )
			foreach ( var key in targets.Keys )
				if ( !controllers.Contains( key ) ) targets.Remove( key );
		if ( !Portable || Enemies.Count > 0 ) DiscoverNpcs();
		ServiceDrops();
		ServicePlayers( elapsed );
		bool sweep = Cleanup && !cleanupEnabled;
		cleanupEnabled = Cleanup;
		for ( int index = 0; index < Simulation.Actors.Count; index++ )
		{
			var a = Simulation.Actors[index];
			var npc = actors[a];
			// Destroy marks the hierarchy before components become invalid. The
			// collider is already unavailable during that final fixed update.
			if ( !npc.IsValid() || npc.GameObject.IsDestroyed )
			{
				actors.Remove( a );
				Enemies.Remove( npc );
				Simulation.Retire( a );
				index--;
				continue;
			}
			// Keep the authored Angel until its death sequence delivers A_Victory.
			// A sweep during the animation still removes it on the following tick.
			if ( a.Health <= 0 && npc.Identity.IsValid() ) ReleaseIdentity( npc );
			bool pendingVictory = a.Type == Kind.Angel && Spear && MapSlot == 20 && !Completed && !a.Free;
			if ( sweep && a.Health <= 0 ) npc.RemoveAt = Time.Now;
			if ( !pendingVictory && !a.Armor && !a.Ghost && !a.Spectre && a.Health <= 0 && Time.Now >= npc.RemoveAt )
			{
				npc.GameObject.Destroy();
				continue;
			}
			if ( a.State == Mode.Dead )
			{
				// The original Angel holds the final death frame for 130 tics
				// before A_Victory. A menu-spawned Angel cannot end a map.
				if ( pendingVictory )
				{
					a.Remaining = Math.Max( 0, a.Remaining - elapsed );
					if ( a.Remaining == 0 ) FinishBoss( npc );
				}
				continue;
			}
			if ( a.Free ) FreeStep( npc, elapsed );
			else if ( !ForeignStep( npc, elapsed ) ) a.Step( elapsed );
			if ( !npc.IsValid() || npc.GameObject.IsDestroyed ) continue;
			if ( a.Armor && a.State == Mode.Dead )
			{
				actors.Remove( a );
				Simulation.Actors[index] = npc.Actor = a.Morph();
				actors.Add( npc.Actor, npc );
				npc.ApplySecondForm();
				if ( a.Free ) npc.Actor.Probe = npc.ProbeDirection;
			}
			npc.Publish();
		}
		RetireMutants();
		StepMissiles( elapsed );
		Simulation.Noise = false;
	}

	internal DosWorld.Player Attacker( GameObject obj )
	{
		if ( obj.IsValid() && obj.GetComponentInParent<PlayerController>() is { } p ) return targets.GetValueOrDefault( p );
		return null;
	}

	void AttackPlayer( Actor actor, DosWorld.Player target, int damage, bool bonus )
	{
		int i = Simulation.Players.IndexOf( target );
		if ( i < 0 || !controllers[i].IsValid() ) return;
		var player = controllers[i];
		var npc = actors[actor];
		if ( !bonus && !actor.Dog && !actor.Contact &&
			VehicleBullet( npc, player.GameObject, player.GameObject.GetBounds().Center, damage ) ) return;
		if ( damage <= 0 ) return;
		var victim = player.GetComponentInParent<IDamageable>();
		ActorDamage( npc, victim, player.WorldPosition + Vector3.Up * Height / 2, damage, !bonus && !actor.Dog && !actor.Contact );
		if ( !player.IsValid() || victim == null || victim.Health <= 0 )
		{
			controllers.RemoveAt( i );
			Simulation.Players.RemoveAt( i );
			targets.Remove( player );
		}
	}

	internal Sprite Image( int frame, bool guest = false )
	{
		var bank = guest ? guestSprites ??= new Sprite[sprites.Length] : sprites;
		if ( bank[frame] != null ) return bank[frame];
		var id = guest ? (Spear ? "wolf3d" : "spear") : MountId;
		var sprite = new Sprite();
		sprite.Animations.Clear();
		sprite.Animations.Add( new Sprite.Animation
		{
			Name = "idle",
			Origin = new Vector2( 0.5f, 1 ),
			FrameRate = 0,
			Frames = [new Sprite.Frame { Texture = Texture.Load( $"mount://{id}/sprites/{frame:D3}.vtex", false ) }]
		} );
		return bank[frame] = sprite;
	}

	internal SpriteRenderer Billboard( GameObject obj, int frame, Vector2 size, bool guest = false )
	{
		var renderer = obj.AddComponent<SpriteRenderer>( false );
		renderer.Sprite = Image( frame, guest );
		renderer.Size = size;
		renderer.TextureFilter = Sandbox.Rendering.FilterMode.Point;
		renderer.Billboard = SpriteRenderer.BillboardMode.YOnly;
		renderer.Opaque = true;
		renderer.Shadows = false;
		renderer.Lighting = false;
		renderer.Enabled = true;
		return renderer;
	}
}

public sealed class WolfDecoration : Component
{
	[Property] public WolfWorld World { get; set; }
	[Property] public int Page { get; set; }
	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer ) World.Billboard( GameObject, Page,
			Page == (World.Spear ? 99 : 95) ? new Vector2( 56 * Height / 72, Height ) : new Vector2( Height / 72 * 64 ) );
	}
}

public sealed partial class WolfEnemy : Component, Component.IDamageable
{
	[Property, Sync( SyncFlags.FromHost )] public WolfWorld World { get; set; }
	[Property] public int SpawnTile { get; set; }
	[Property] public WolfBonus Loot { get; set; }
	[Sync( SyncFlags.FromHost )] public int Pose { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector3 Location { get; private set; }
	[Sync( SyncFlags.FromHost )] public float Health { get; private set; }
	internal Actor Actor { get; set; }
	internal float RemoveAt { get; set; } = float.PositiveInfinity;
	SpriteRenderer visual;
	int page;
	bool secondForm;

	internal void ApplySecondForm()
	{
		var def = DosWorld.Profile( DosWorld.Kind.HitlerReal );
		GameObject.Name = def.Name;
		Archetype = (int)DosWorld.Kind.HitlerReal;
		RemoveAt = float.PositiveInfinity;
		var box = GetComponent<BoxCollider>( true );
		box.Scale = new Vector3( def.Width, def.Width, ClassicMap.Height * def.HeightScale );
		box.Center = Vector3.Up * (box.Scale.z / 2);
	}

	internal void Publish()
	{
		var a = Actor;
		var next = a.Free ? LocalPosition : new Vector3( (64 - a.X / (float)F) * Tile, a.Y / (float)F * Tile, 2 );
		if ( Location != next ) LocalPosition = Location = next;
		int pose = a.Sprite | (!a.Boss && !a.Ghost && a.State is Mode.Stand or Mode.Path or Mode.Chase ? (a.Facing + 1) << 16 : 0);
		if ( Pose != pose ) Pose = pose;
		if ( Health == a.Health ) return;
		if ( Health > 0 && a.Health <= 0 && !a.Ghost && WolfWorld.Cleanup ) RemoveAt = Time.Now + 30;
		Health = a.Health;
		if ( Health <= 0 )
		{
			Opponent = null;
			Focus = Retaliation = null;
			ForgetPath();
			Route = null;
			if ( a.Ghost ) World.ReleaseIdentity( this );
		}
		else if ( Identity.IsValid() ) Identity.Health = Health;
		var box = GetComponent<BoxCollider>( true );
		if ( box.IsValid() && box.Enabled != (Health > 0) ) box.Enabled = Health > 0;
	}

	void IDamageable.OnDamage( in DamageInfo hit )
	{
		if ( !Networking.IsHost || Actor == null || Health <= 0 || hit.Damage <= 0 ) return;
		var attacker = World.Attacker( hit.Attacker );
		if ( hit.Tags.Contains( "bullet" ) && (attacker != null || hit.Attacker.IsValid() &&
			hit.Attacker.GetComponentInParent<Sandbox.Npcs.BaseNpc>().IsValid()) ) World.Simulation.Noise = true;
		int amount = (int)MathF.Min( Health, MathF.Ceiling( hit.Damage ) );
		var source = hit.Attacker;
		if ( amount >= Health && !Actor.Ghost )
			source = World.KillSource( hit, GameObject );
		SourceHit( amount, source, hit );
	}

	internal void SourceHit( int amount, GameObject source, in DamageInfo hit )
	{
		if ( Health <= 0 || Actor == null ) return;
		if ( amount < Health ) World.Retaliate( this, source );
		Actor.Hit( amount, World.Attacker( source ) );
		Publish();
		if ( Health == 0 && !Actor.Ghost )
		{
			World.Defeated( this, source );
			World.NotifyDeath( this, hit, source );
		}
	}

	protected override void OnUpdate()
	{
		if ( Pose == 0 || !World.IsValid() ) return;
		if ( !Networking.IsHost )
		{
			if ( LocalPosition != Location ) LocalPosition = Location;
			if ( !FromSpear && (Pose & 65535) is >= 345 and <= 359 && !secondForm )
			{
				ApplySecondForm();
				secondForm = true;
			}
			if ( appliedHealth != Health )
			{
				var box = GetComponent<BoxCollider>( true );
				if ( box.IsValid() ) box.Enabled = Health > 0;
				appliedHealth = Health;
			}
		}
		if ( Application.IsDedicatedServer || !Scene.Camera.IsValid() ) return;
		int frame = Pose & 65535, dir = (Pose >> 16) - 1;
		if ( dir >= 0 )
		{
			var delta = Scene.Camera.WorldPosition - WorldPosition;
			if ( delta.x * delta.x + delta.y * delta.y >= 1 )
			{
				float angle = MathF.Atan2( delta.y, delta.x ) * 180 / MathF.PI;
				frame += (int)MathF.Floor( (angle - 180 - dir * 45 + 22.5f) / 45 ) & 7;
			}
		}
		if ( frame == page && visual.IsValid() ) return;
		if ( !visual.IsValid() && SpawnTile < 0 ) visual = GetComponent<SpriteRenderer>();
		if ( !visual.IsValid() )
		{
			visual = World.Billboard( GameObject, frame, new Vector2( 56 * Height / 72, Height ), FromSpear != World.Spear );
		}
		else
		{
			visual.Size = new Vector2( 56 * Height / 72, Height );
			visual.Sprite = World.Image( frame, FromSpear != World.Spear );
		}
		visual.PlayAnimation( 0 );
		page = frame;
	}
	float appliedHealth = -1;
}
