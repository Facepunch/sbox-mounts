using Sandbox;
using System;
using System.Linq;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	internal SwimData BuildSewerCreatures( GameObject world, PcMeshes meshes, string name )
	{
		var groups = ReadGroups();
		var troop = groups.Find( g => g.Type == 0x54726f70 );
		Require( troop.Count == 23 && troop.Stride == 288 );
		var assembly = world.AddComponent<SewerCreatures>();
		assembly.Encounter = world.GetComponentsInChildren<EchoEncounter>().Single();
		assembly.Parts = new SewerPart[5];
		for ( int i = 16; i <= 20; ++i )
		{
			int offset = troop.Offset + i * troop.Stride;
			int p = objectOrigin + offset;
			int link = Big( p + 108 );
			var obj = Resolve( groups, link );
			int q = Payload( link, 160 );
			Require( obj.Type == Dfob && Big( q + 148 ) == offset && Big( p + 112 ) == (i == 16 ? 0x101 : 0x201) );
			Require( Big( p + 116 ) == 0 && Big( p + 124 ) == 0x3FC00000 );
			var actor = world.Children.Single( c => c.Name == $"City Trop {i} Dfob {obj.Index}" );
			actor.LocalPosition = (SewerMotion.Base + Vector3.Up * 30) * PcMeshes.Scale;
			actor.Tags.Add( "sewer_creature" );
			actor.Tags.Add( "npc" );
			var part = actor.AddComponent<SewerPart>();
			assembly.Parts[i - 16] = part;
			part.Assembly = assembly;
			part.Slot = i;
			part.Dfob = obj.Index;
			var bounds = Position( p + 92, true );
			float top = BitConverter.Int32BitsToSingle( Big( p + 104 ) );
			var hull = actor.AddComponent<BoxCollider>();
			hull.Center = Vector3.Up * ((bounds.z + top) * .5f * PcMeshes.Scale);
			hull.Scale = new Vector3( 2 * bounds.x, 2 * bounds.x, top - bounds.z ) * PcMeshes.Scale;
			hull.Enabled = false;
		}
		return BuildSewerSwimmers( assembly, meshes, name );
	}
}

// All coordinates here are PC working positions, before the level transform.
internal static class SewerMotion
{
	internal static Vector3 Base => new( 672, -10, 31 );
	internal static Vector3 Anchor( int index ) => index switch
	{
		0 => new( 675, 18, 69 ), 1 => new( 703, -8, 57 ), 2 => new( 690, -21, 77 ),
		3 => new( 672, -36, 47 ), 4 => new( 644, -8, 53 ),
		_ => throw new ArgumentOutOfRangeException( nameof( index ) )
	};

	internal static int Maximum( bool eye, int difficulty ) => difficulty switch
	{
		1 => eye ? 400 : 10, 3 => eye ? 500 : 100, _ => eye ? 450 : 20
	};

	// 4A0446 compares before rounding to R32. Exactly zero never expires.
	internal static bool Expired( ref float timer, float dt )
	{
		if ( timer <= 0 ) return false;
		double remaining = (double)timer - dt;
		timer = (float)Math.Max( remaining, 0 );
		return remaining < 0;
	}

	internal static float Ceiling( float hp, int maximum ) => hp > maximum * .8 ? 126 :
		hp > maximum * .6 ? 60 : hp > maximum * .4 ? 100 : hp > maximum * .2 ? 60 : 100;

	internal static Vector3 Move( Vector3 p, Vector3 target, int slot, int registration,
		ref bool returning, float ceiling, float clock, float dt )
	{
		bool eye = slot == 16;
		var delta = target - p;
		if ( eye && delta.LengthSquared < 1600 ) returning = true;
		var direction = returning ? (Anchor( registration ) - p).Normal : delta.Normal;
		if ( returning ) direction = direction.WithZ( MathF.Abs( direction.z ) );
		p += direction * ((returning ? 40 : 20) * dt);
		// The three oscillations are applied once per movement callback.
		float Wave( int rate ) => MathF.Sin( (clock * rate + 15 * (slot % 5)) * (MathF.PI / 180) );
		p += new Vector3( .6f * Wave( 108 ), .4f * Wave( 72 ), 2 * Wave( 36 ) );
		float floor = eye ? ceiling - 10 : -2000;
		if ( p.z > ceiling ) p = p.WithZ( MathF.Max( ceiling, p.z - dt - 5 ) );
		if ( p.z < floor ) p = p.WithZ( MathF.Min( floor, p.z + dt + 5 ) );
		if ( eye ) p = Base.WithZ( p.z ) + (Base - target).WithZ( 0 ).Normal * 20;
		return p;
	}

	internal static bool ClampReach( ref Vector3 p, bool eye )
	{
		var radial = (p - Base).WithZ( 0 );
		float dz = p.z - Base.z;
		float radius = eye ? 25 : MathF.Min( 60, 35 + dz * .2f + 5 * MathF.Max( 0, dz - 81 ) );
		if ( radial.Length <= radius ) return false;
		p = Base.WithZ( p.z ) + radial.Normal * radius;
		return true;
	}

	// 411230: two horizontal radii reduced by a positive vertical gap.
	internal static bool Contact( Vector3 delta, float radius, float bottom, float top )
	{
		float reach = 6 + radius - MathF.Max( 0, MathF.Max( delta.z + bottom - 3, -3 - delta.z - top ) );
		return reach > 0 && delta.WithZ( 0 ).LengthSquared < reach * reach;
	}

	internal static void Knots( Vector3[] points, Vector3 p, Vector3 end, Vector3 control )
	{
		points[0] = p;
		points[1] = (p + (control + end) * .5f) * .5f;
		points[2] = (end + (p + control) * .5f) * .5f;
		points[3] = end;
		for ( int n = 4; n <= 6; ++n )
		{
			points[n] = end;
			for ( int i = n - 1; i > 0; --i ) points[i] = (points[i - 1] + points[i]) * .5f;
		}
	}

	internal static Vector3 Pull( Vector3 p, int difficulty, float dt, out bool eat )
	{
		var inward = (Base - p).WithZ( 0 );
		var motion = Vector3.Down * (.5f * dt);
		eat = inward.LengthSquared <= 9 && p.z < 33;
		if ( inward.LengthSquared <= 9 ) return motion;
		inward = inward.Normal;
		var tangent = new Vector3( -inward.y, inward.x, 0 );
		return motion + inward * (6 * dt) + tangent * ((2 + 4 * (difficulty - 1)) * dt);
	}
}

public sealed class SewerCreatures : Component
{
	[Property] public SewerPart[] Parts { get; set; }
	[Property] public EchoEncounter Encounter { get; set; }
	internal const int Difficulty = 3;
	internal PlayerController Player => Encounter.IsValid() ? Encounter.CombatPlayer : null;
	int registered;
	float clock;
	SewerWater water;
	SoundEvent impact, pain, death;

	internal float Roll() => Encounter.Roll();

	internal bool Signal( int dfob, int command )
	{
		if ( !Networking.IsHost || Scene.IsEditor || Parts == null ) return false;
		foreach ( var part in Parts )
		{
			if ( !part.IsValid() || part.Dfob != dfob ) continue;
			switch ( command )
			{
				case 0x4D737431: // Mst1, linked list order rather than Trop order
					if ( !part.Registered )
					{
						GetComponent<CityMusic>()?.Boss();
						part.Activate( registered++ );
					}
					return true;
				case 0x52656331: part.Recall( 5 + 10 * Roll() ); return true;
				case 0x5265636F: part.Recall( 15 ); return true;
				default: return false;
			}
		}
		return false;
	}

	internal void RecallAll()
	{
		foreach ( var part in Parts )
			if ( part.IsValid() ) part.Recall( 5 + 10 * Roll() );
	}

	internal void Died( SewerPart part )
	{
		if ( part.Slot == 16 )
			foreach ( var limb in Parts )
				if ( limb.IsValid() && limb != part ) limb.EyeDied();
		GetComponent<SewerScripts>()?.Mort( part.Dfob );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || Scene.IsEditor || Parts == null ) return;
		clock += Time.Delta;
		if ( registered == 0 || !Encounter.IsValid() ) return;
		foreach ( var part in Parts )
			if ( part.IsValid() && part.Active && part.Registered ) part.Step( clock, Time.Delta );
	}

	internal Vector3 LocalPoint( Vector3 position ) => WorldTransform.PointToLocal( position ) / PcMeshes.Scale;

	internal void Spike( SewerPart limb )
	{
		if ( !water.IsValid() ) water = GetComponent<SewerWater>();
		water?.Spike( Player, limb.GameObject );
	}

	internal void Attack( Vector3 point, bool hurt )
	{
		float rate = (hurt ? 1.3f : .7f) * (.7f + .6f * Roll());
		Cue( ref pain, "creatatk", point, rate, 30000 );
	}

	internal void Swirl( SewerPart eye, Vector3 position, float dt )
	{
		if ( !water.IsValid() ) water = GetComponent<SewerWater>();
		if ( !water.IsValid() || !water.Submerged( Player.GameObject ) ) return;
		water.Swirl( Player );
		var motion = SewerMotion.Pull( position, Difficulty, dt, out bool eat );
		if ( eat )
		{
			Cue( ref pain, "creatatk", eye.WorldPosition, .4f + .2f * Roll(), 32700 );
			water.Eat( Player, eye.GameObject );
		}
		if ( Player.IsValid() ) Player.WorldPosition += WorldRotation * (motion * PcMeshes.Scale);
	}

	internal void Impact( Vector3 point ) => Cue( ref impact, "ex-tiny1", point, 1, 30000 );
	internal void Voice( Vector3 point, bool lethal )
	{
		float pitch = .7f + .6f * Roll();
		if ( lethal )
		{
			Cue( ref death, "creatdie", point, .7f * pitch, 30000 );
			if ( Encounter.IsValid() ) Encounter.CreatureBurst( point );
		}
		else Cue( ref pain, "creatatk", point, .65f * pitch, 30000 );
	}

	static void Cue( ref SoundEvent cue, string name, Vector3 point, float pitch, float volume )
	{
		if ( cue == null )
		{
			var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
			if ( file == null || !file.IsValid ) return;
			cue = new SoundEvent { Sounds = [file], Distance = 100 * PcMeshes.Scale,
				MinDistance = 10 * PcMeshes.Scale, DistanceAttenuation = true };
		}
		var handle = Sound.Play( cue, point );
		if ( handle == null ) return;
		handle.Pitch = pitch;
		handle.Volume = volume / 32700;
	}

	protected override void OnDisabled()
	{
		water = null;
		impact = pain = death = null;
	}
}

public sealed class SewerPart : MountedNpc, Component.IDamageable
{
	[Property] public SewerCreatures Assembly { get; set; }
	[Property] public int Slot { get; set; }
	[Property] public int Dfob { get; set; }
	int index = -1;
	bool returning, terminal, acquired, eyeDead;
	float frozen, recall, countdown = -1, wait = 1.5f;
	bool Eye => Slot == 16;
	internal bool Registered => index >= 0;
	internal override bool CombatReady => Registered && acquired && !terminal && Assembly.IsValid() &&
		Assembly.Active && EchoEncounter.Living( Assembly.Player );

	// Defer BaseNpc registration until the first scripted Mst1.
	protected override void OnStart() { }

	internal void Activate( int registration )
	{
		index = registration;
		MaxHealth = SewerMotion.Maximum( Eye, SewerCreatures.Difficulty );
		RegisterActor( 3 * PcMeshes.Scale );
		HitPoints = MaxHealth;
		GetComponent<BoxCollider>( true ).Enabled = true;
	}

	internal bool Freeze()
	{
		if ( !Networking.IsHost || terminal || !Registered ) return false;
		bool first = frozen <= 0;
		frozen = 10;
		return first;
	}

	internal void Recall( float duration )
	{
		returning = true;
		recall = duration;
	}

	internal void EyeDied()
	{
		eyeDead = true;
		if ( Registered && !terminal ) countdown = (index + 1) * 1.5f;
	}

	// 401490 receives the raised endpoint only in the dormant branch.
	internal (Vector3 Start, Vector3 End, Vector3 Control) Tether()
	{
		var p = LocalPosition / PcMeshes.Scale;
		var a = SewerMotion.Anchor( Registered ? index : Slot % 5 );
		var control = ((a + p) * .5f + a - SewerMotion.Base).WithZ( MathF.Max( a.z, p.z ) + 50 );
		return (p, Registered ? a : a + Vector3.Up * 20, control);
	}

	internal void Step( float clock, float dt )
	{
		if ( terminal ) return;
		if ( SewerMotion.Expired( ref countdown, dt ) )
		{
			HitPoints = 0;
			return;
		}
		if ( frozen > 0 ) frozen -= dt;
		if ( !acquired && frozen > 0 ) return;
		if ( !acquired )
		{
			// Mst1 sets +74 bit 20. Consume only after the initial +80 delay
			// and a living human, without requiring a second distance gate.
			wait -= dt;
			if ( wait > 0 || !EchoEncounter.Living( Assembly.Player ) ) return;
			acquired = true;
		}
		if ( !CombatReady ) return;
		var p = LocalPosition / PcMeshes.Scale;
		var player = Assembly.Player;
		var target = Assembly.LocalPoint( player.WorldPosition );
		var eye = WorldPosition + Vector3.Up * (3 * PcMeshes.Scale);
		var other = ImperialTargets.Nearest( this, eye, Vector3.Forward, -1,
			ImperialTargets.IgnorePlayers ? float.MaxValue : (player.WorldPosition - eye).LengthSquared, true );
		if ( ImperialTargets.IgnorePlayers && !other.IsValid() ) return;
		bool human = !other.IsValid() || other.GameObject == player.GameObject;
		if ( !human ) target = Assembly.LocalPoint( ImperialTargets.Center( other ) );
		if ( !Assembly.Encounter.PatrolRange( (target - p).WithZ( 0 ) * PcMeshes.Scale ) ) return;
		if ( !Eye )
		{
			var delta = Assembly.LocalPoint( player.WorldPosition ) - p;
			if ( !ImperialTargets.IgnorePlayers && SewerMotion.Contact( delta, 2.25f, 0, 6 ) )
			{
				Assembly.Spike( this );
				Recall( 5 + 10 * Assembly.Roll() );
			}
			else if ( !human && other.GetComponent<BoxCollider>() is {} box )
			{
				var half = box.Scale / (2 * PcMeshes.Scale);
				if ( SewerMotion.Contact( target - p, half.x, -half.z, half.z ) )
				{
					((IDamageable)other).OnDamage( new DamageInfo( 10 * (.7f + .3f * Assembly.Roll()), GameObject, null )
						{ Origin = WorldPosition, Position = ImperialTargets.Center( other ) } );
					Recall( 5 + 10 * Assembly.Roll() );
				}
			}
		}
		if ( returning )
		{
			recall -= dt;
			if ( recall < 0 || recall > 15 )
			{
				returning = false;
				recall = 5 + 10 * Assembly.Roll();
			}
		}
		var flat = (target - p).WithZ( 0 );
		EchoPursuit.Turn( this, WorldRotation * Vector3.Left, Assembly.WorldRotation * flat, true, dt );
		if ( Eye )
		{
			// 4A280C replaces both horizontal bounds on the first targeted pass.
			var hull = GetComponent<BoxCollider>();
			if ( hull.Scale.x != 16 * PcMeshes.Scale ) hull.Scale = new Vector3( 16, 16, 6 ) * PcMeshes.Scale;
		}
		float ceiling = Eye ? SewerMotion.Ceiling( HitPoints, SewerMotion.Maximum( true, SewerCreatures.Difficulty ) ) : 122;
		if ( frozen <= 0 ) p = SewerMotion.Move( p, target, Slot, index, ref returning, ceiling, clock, dt );
		if ( Eye && human ) Assembly.Swirl( this, target, dt );
		if ( SewerMotion.ClampReach( ref p, Eye ) ) Recall( 5 + 10 * Assembly.Roll() );
		LocalPosition = p * PcMeshes.Scale;
	}

	float IDamageable.Health { get => Registered ? HitPoints : 0; set => HitPoints = value; }

	void IDamageable.OnDamage( in DamageInfo info )
	{
		if ( !Networking.IsHost || Scene.IsEditor || !Assembly.IsValid() || !Registered || terminal ||
			!float.IsFinite( info.Damage ) || info.Damage <= 0 ) return;
		var hit = Scene.Trace.Ray( WorldPosition + Vector3.Up * (3 * PcMeshes.Scale), info.Position )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "trigger" ).Run();
		if ( hit.StartedSolid || hit.Hit && hit.Fraction < 1 ) return;
		if ( !info.Attacker.IsValid() || info.Attacker.GetComponentInParent<EchoCombat>() is not { Beast: true } )
			Assembly.Impact( WorldPosition );
		acquired = true;
		frozen = 0;
		float hp = HitPoints - (Eye ? MathF.Min( info.Damage, 30 ) : info.Damage);
		if ( Eye ) BossHud.Hit( this, info );
		if ( hp <= 0 && !Eye && !eyeDead )
		{
			// 49FE05 resets in place. Never send a transient zero through
			// BaseNpc.Health, which would synchronously retire the actor.
			Assembly.Voice( WorldPosition, true );
			LocalPosition = SewerMotion.Anchor( index ) * PcMeshes.Scale;
			HitPoints = MaxHealth;
		}
		else
		{
			HitPoints = MathF.Max( hp, 0 );
			if ( hp > 0 ) Assembly.Voice( WorldPosition, false );
		}
		if ( !Eye )
		{
			Recall( 5 + 10 * Assembly.Roll() );
			Assembly.RecallAll();
		}
	}

	protected override void BeginPcDeath()
	{
		if ( terminal || !Registered ) return;
		terminal = true;
		GetComponent<BoxCollider>( true ).Enabled = false;
		Assembly.Voice( WorldPosition, true );
		// 408160 unlinks Dfob and clears active bit 2 before Mort.
		foreach ( var renderer in GameObject.GetComponentsInChildren<ModelRenderer>( true ) )
			renderer.Enabled = false;
		Assembly.Died( this );
	}

	protected override void OnDeath( IDamageable.DeathEvent death ) { }
}
