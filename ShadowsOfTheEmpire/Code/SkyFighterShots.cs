using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

public sealed partial class SkyFighters
{
	struct Bolt
	{
		internal Vector3 At, Direction;
		internal GameObject Source;
		internal ModelRenderer Visual;
		internal float Remaining, Amount;
	}
	struct Flash
	{
		internal ModelRenderer Visual;
		internal float Age;
	}
	Bolt[] bolts;
	Flash[] flashes;
	int flashNext;
	Vector3 socket = new( 0, 0, -1 );
	float lastShot;
	int azimuth, elevation;
	readonly Dictionary<int, SoundEvent> cues = new();

	void Damage( GameObject from, Component victim, float amount, Vector3 at )
	{
		receivers.Clear();
		if ( victim.IsValid() && victim is IDamageable hit )
			hit.OnDamage( new DamageInfo( victim is Outrider ? amount * VehicleCombat.OutriderRatio : amount, from, from )
				{ Position = at, Origin = from.WorldPosition } );
	}

	// 411230 uses XY separation plus any vertical gap between the two
	// axial spans. 49B094 requires positive penetration, excluding tangency.
	static float Depth( Vector3 delta, float radius, float bottom, float top )
	{
		float gap = Math.Max( 0, Math.Max( bottom - delta.z - 10, delta.z - 10 - top ) );
		return 10 + radius - gap - MathF.Sqrt( delta.x*delta.x + delta.y*delta.y );
	}

	bool Contact( Slot s )
	{
		float best = Chase ? Depth( s.Point - origin, 18, -13, 9 ) : Depth( s.Point - origin, 20, -14, 10 );
		bool player = true;
		// Turret missions exclude the shooter's class. Free flight allows
		// collisions between craft, but TieF receivers reject TieF shots.
		if ( !Chase ) foreach ( var other in slots )
		{
			if ( s == other || other.State < 0 ) continue;
			float depth = Depth( s.Point - other.Point, 10, -10, 10 );
			if ( depth <= best ) continue;
			best = depth;
			player = false;
		}
		if ( best <= 0 ) return false;
		Burst( WorldTransform.PointToWorld( s.Point*Unit ), 1 );
		if ( player ) Audio( 3, s.Body.WorldPosition, .25f + .25f*Roll(), 1 );
		Kill( s, player );
		if ( player ) Damage( s.Body, ship, 4, ship.WorldPosition );
		return true;
	}

	void Shoot( Slot s, Vector3 delta, float dt )
	{
		if ( s.Delay > 0 ) { s.Delay -= dt; return; }
		bool viper = s.Role == 2;
		bool escort = s.Role == 4;
		float amount = escort ? 1 : viper ? 25 : 18;
		float jitter = .012f * (s.Index % 10);
		var aim = s.Rotation;
		if ( escort )
		{
			s.Delay = .1f + .5f * Roll();
			socket = new Vector3( Roll() > .5f ? -12 : 12, 10, Roll() > .5f ? -5.6f : 5.6f );
		}
		else
		{
			s.Delay = viper ? (Roll() <= .6f ? .1f : .4f) : .1f + .5f * Roll();
			if ( Time.Now - lastShot > .2 )
			{
				int error = viper ? 2 : 4;
				azimuth = (int)((Roll()*2-1)*error);
				elevation = (int)((Roll()*2-1)*error);
			}
			if ( Chase )
			{
				var angles = delta.EulerAngles;
				angles.yaw += azimuth;
				angles.pitch -= elevation;
				aim = angles.ToRotation();
				if ( s.State != 0 || aim.Forward.Dot( s.Heading ) <= (viper ? .707f : .80f) ) return;
			}
			lastShot = Time.Now;
		}
		int capacity = Chase ? 20 : 10;
		bolts ??= new Bolt[Chase ? 20 : 26];
		int end = escort ? bolts.Length : capacity;
		for ( int i = escort ? capacity : 0; i < end; i++ )
		{
			if ( bolts[i].Remaining > 0 ) continue;
			Launch( i, WorldTransform.PointToWorld( (s.Point + Offset( aim, socket )) * Unit ),
				WorldRotation * aim.Forward, s.Index, amount, escort );
			break;
		}
		Audio( escort ? 61 : viper ? 71 : 69, s.Body.WorldPosition,
			(viper ? 1.5f + Roll() : 1) - jitter, .3f + .7f * 22000 / 32700 );
	}

	ModelRenderer Visual( string name, Model model )
	{
		var obj = new GameObject( GameObject, true, name );
		obj.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var view = obj.AddComponent<ModelRenderer>();
		view.Model = model;
		return view;
	}

	internal void Launch( int id, Vector3 pos, Vector3 direction, int slot, float amount, bool escort )
	{
		if ( slots == null || (uint)slot >= slots.Length ) return;
		var owner = slots[slot].Body;
		if ( motion.IsValid() ) SkyMotion.Fire( motion.Id, id, pos, direction, slot, escort );
		bolts ??= new Bolt[Chase ? 20 : 26];
		ref var b = ref bolts[id];
		if ( !b.Visual.IsValid() ) b.Visual = Visual( "TieF bolt", escort ? EscortBolt : EnemyBolt );
		b.At = pos;
		b.Direction = direction;
		b.Source = owner;
		b.Remaining = Chase ? 5 : 1;
		b.Amount = amount;
		b.Visual.WorldPosition = pos;
		b.Visual.WorldRotation = Rotation.LookAt( direction ) * Rotation.FromYaw( -90 );
		b.Visual.WorldScale = new Vector3( 1,100,1 );
		b.Visual.Enabled = true;
	}

	void AdvanceBolts( float dt )
	{
		if ( bolts == null ) return;
		foreach ( ref var b in bolts.AsSpan() )
		{
			if ( b.Remaining <= 0 ) continue;
			var end = b.At + b.Direction * (1300 * Unit * Math.Min( dt, b.Remaining ));
			b.Remaining -= dt;
			var ray = Scene.Trace.Ray( b.At, end );
			if ( b.Source.IsValid() ) ray = ray.IgnoreGameObjectHierarchy( b.Source );
			var trace = ray.Run();
			if ( trace.Hit )
			{
				b.Remaining = 0;
				if ( Networking.IsHost )
				{
					if ( trace.GameObject.IsValid() && !trace.GameObject.GetComponentInParent<SkyWing>().IsValid() )
						Damage( b.Source.IsValid() ? b.Source : GameObject, trace.GameObject.GetComponentInParent<IDamageable>() as Component, b.Amount, trace.EndPosition );
					Burst( trace.EndPosition, 1 );
				}
			}
			b.At = end;
			if ( b.Remaining <= 0 ) { b.Source = null; b.Visual.Enabled = false; }
			else b.Visual.WorldPosition = end;
		}
	}

	void Impact( Slot s, bool lethal )
	{
		float gain = .7f+.2f*Roll();
		float pitch = lethal ? .7f+.5f*Roll() : 1.8f+.4f*Roll();
		Audio( lethal ? 29 : 32, s.Body.WorldPosition, pitch, .3f+.7f*gain );
	}

	internal void Audio( int id, Vector3 at, float rate, float gain )
	{
		if ( motion.IsValid() ) SkyMotion.SoundCue( motion.Id, id, at, rate, gain );
		if ( !cues.TryGetValue( id, out var cue ) )
		{
			string name = id switch
			{
				3 => "bikehit2", 5 => "beeps", 29 => "ex-lrg1", 32 => "ex-tiny1",
				61 => "spdrgun2", 69 => "ti_ls04", 71 => "trbolasr", _ => null
			};
			if ( name == null ) return;
			var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
			if ( file == null || !file.IsValid ) return;
			cues[id] = cue = new SoundEvent { Sounds = [file], UI = true };
		}
		var handle = Sound.Play( cue, at );
		if ( handle == null ) return;
		handle.Pitch = rate;
		handle.Volume = gain;
	}

	internal void Burst( Vector3 point, float size )
	{
		if ( motion.IsValid() ) SkyMotion.Blast( motion.Id, point, size );
		flashes ??= new Flash[Chase ? 21 : 60];
		ref var f = ref flashes[flashNext];
		flashNext = (flashNext+1)%flashes.Length;
		if ( !f.Visual.IsValid() ) f.Visual = Visual( "TieF blast", Blast[^1] );
		f.Visual.Enabled = true;
		f.Visual.WorldPosition = point;
		f.Visual.WorldScale = Vector3.One * size;
		f.Age = 0;
	}

	protected override void OnUpdate()
	{
		if ( !Networking.IsHost ) AdvanceBolts( Time.Delta );
		if ( flashes == null ) return;
		foreach ( ref var f in flashes.AsSpan() )
		{
			if ( !f.Visual.IsValid() || !f.Visual.Enabled ) continue;
			f.Age += Time.Delta;
			int index = Blast.Length - 1 - (int)(f.Age/.05f);
			if ( index < 0 ) { f.Visual.Enabled = false; continue; }
			f.Visual.Model = Blast[index];
			if ( Scene.Camera.IsValid() ) f.Visual.WorldRotation = Scene.Camera.WorldRotation;
		}
	}

	void ReleaseEffects()
	{
		bolts = null;
		flashes = null;
		cues.Clear();
	}
}
