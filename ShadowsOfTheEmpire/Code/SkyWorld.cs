using System;
using Sandbox;

namespace ShadowsOfTheEmpire;

public sealed class SkyWorld : Component
{
	[Property] public int Level { get; set; }
	[Property] public float FieldAngle { get; set; }
	internal Func<float> Roll;
	internal Action<int,Vector3,Vector3,float> Fire;
	readonly SkyWorldState state = new();
	SkyWorldTarget[] targets;
	SkyWorldPiece[] pieces;
	internal bool Interior => state.Interior;
	internal bool SuppressFighters => Interior || state.Cores == 0;
	internal bool SequenceActive => state.Sequence >= 0;
	internal bool ChaseFinished => state.ChaseFinished;
	internal bool LevelComplete => state.LevelComplete;
	internal bool Escaped => state.Escaped;
	internal int Turrets => state.Turrets;
	internal int Cores => state.Cores;
	internal float EscapeTime => state.EscapeTime;
	internal int Cue => state.Cue;
	SoundHandle voice, core, first, second, third;

	static SoundHandle Play( string name, float pitch )
	{
		var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
		if ( file == null || !file.IsValid ) return null;
		var handle = Sound.Play( new SoundEvent { Sounds = [file], UI = true } );
		if ( handle != null )
		{
			handle.ListenLocal = true;
			handle.Pitch = pitch;
		}
		return handle;
	}

	// DATA30 has twelve shell parts and four PRBTs. Keep the authored
	// visibility independent from host-only target selection and damage.
	internal int PublishStation( NetDictionary<int, Transform> guns )
	{
		Bind();
		int hidden = 0;
		for ( int i = 0; i < pieces.Length; ++i )
		{
			var piece = pieces[i];
			if ( !piece.IsValid() ) continue;
			if ( piece.Hidden ) hidden |= 1 << i;
			if ( i >= 12 && (!guns.TryGetValue( i, out var old ) || old != piece.LocalTransform) )
				guns[i] = piece.LocalTransform;
		}
		return hidden;
	}

	internal void RestoreStation( NetDictionary<int, Transform> guns, int hidden, Vector4 objectives )
	{
		Bind();
		state.Turrets = (int)objectives.x;
		state.Cores = (int)objectives.y;
		state.Sequence = objectives.z == 2 ? 0 : -1;
		state.Interior = objectives.w != 0;
		for ( int i = 0; i < pieces.Length; ++i )
		{
			var piece = pieces[i];
			if ( !piece.IsValid() ) continue;
			piece.Hidden = (hidden & (1 << i)) != 0;
			if ( i >= 12 && guns.TryGetValue( i, out var pose ) && piece.LocalTransform != pose )
				piece.LocalTransform = pose;
		}
	}

	void Bind()
	{
		if ( pieces != null || Level != 30 ) return;
		pieces = new SkyWorldPiece[16];
		targets = new SkyWorldTarget[4];
		foreach ( var child in GameObject.Children )
		{
			if ( child.GetComponent<SkyWorldPiece>() is not {} part ) continue;
			pieces[part.Index] = part;
			if ( part.Index >= 12 ) targets[part.Index-12] = new( part.Original, part.Heading );
		}
	}

	// dHIT selects a live PRBT until it is converted. Stds instead
	// selects a literal 100%, independent of actor durability.
	SkyWorldTarget indicated;
	int hitKind;
	float hitTime;
	void Indicate( int kind, SkyWorldTarget gun = null )
	{
		hitKind = kind;
		indicated = gun;
		hitTime = 10;
	}

	internal void WorldHit( Vector3 contact )
	{
		if ( Level != 30 || !Networking.IsHost ) return;
		var p = WorldTransform.PointToLocal( contact ) / PcMeshes.Scale;
		if ( p.z > -906 && (double)p.x * p.x + (double)p.y * p.y > 4800d * 4800 )
			Indicate( 100 );
	}

	internal void PublishHit( Outrider player, int difficulty )
	{
		int percent = hitKind switch
		{
			100 => 100,
			1 => state.Cores * 25,
			_ => indicated == null ? -1 : (int)Math.Clamp( indicated.Health * 100d / (20 + 10 * difficulty), 0, 100 )
		};
		player.SetHitDisplay( hitKind, percent, (int)(255 * Math.Clamp( hitTime, 0, 1 )) );
	}

	internal bool Shot( int slot, float damage, int mask )
	{
		if ( !Networking.IsHost || Level != 30 || (uint)slot >= 4 ) return false;
		Bind();
		var gun = targets[slot];
		if ( !gun.Shot( damage, mask ) ) return false;
		Indicate( gun.Inner ? 1 : 0, gun );
		return true;
	}

	// 411500 is one scan with immediate callbacks. The missile caller
	// owns TieF priority and the separate 50 then 75 scans.
	internal bool Proximity( Vector3 localPosition, float radius )
	{
		if ( !Networking.IsHost || Level != 30 ) return false;
		Bind();
		bool hit = false;
		foreach ( var target in targets )
		{
			if ( !target.Prox( localPosition / PcMeshes.Scale, radius ) ) continue;
			Indicate( target.Inner ? 1 : 0, target );
			hit = true;
		}
		return hit;
	}

	internal bool Trace( Vector3 localFrom, Vector3 localTo, out int slot, out float fraction )
	{
		slot = -1;
		fraction = 1;
		if ( !Networking.IsHost || Level != 30 ) return false;
		Bind();
		var from = localFrom / PcMeshes.Scale;
		var delta = (localTo - localFrom) / PcMeshes.Scale;
		float length = delta.Length;
		if ( length == 0 ) return false;
		float best = length;
		for ( int i = 0; i < targets.Length; i++ )
		{
			float t = targets[i].Hit( from, delta / length, length );
			if ( t <= 0 || (slot >= 0 && t >= best) ) continue;
			best = t;
			slot = i;
		}
		fraction = best / length;
		return slot >= 0;
	}

	// Caller advances once per active mission tick. No independent clock
	// runs while loading a map or waiting for the campaign player.
	internal void Advance( Vector3 localShipPosition, float dt, int difficulty, bool finish )
	{
		if ( !Networking.IsHost || dt <= 0 || state.LevelComplete ) return;
		if ( Level == 29 )
		{
			FieldAngle += 20 * dt;
			if ( FieldAngle > 360 ) FieldAngle -= 360;
			state.Chase( finish, dt );
			return;
		}
		if ( Level != 30 ) return;
		Bind();
		var point = localShipPosition / PcMeshes.Scale;
		if ( hitTime > 0 ) hitTime -= dt;
		int oldCores = state.Cores;
		bool started = SequenceActive;
		for ( int i = 0; i < 4; ++i )
		{
			var gun = targets[i];
			var part = pieces[i+12];
			int result = gun.Update( difficulty, dt );
			state.Credit( result );
			if ( result == 1 ) Indicate( 0 );
			if ( Roll != null )
			{
				// Three displacement samples in 43B313..43B36E, before
				// either the outer or converted target path is selected.
				Roll(); Roll(); Roll();
			}
			if ( !gun.Inner && !ImperialTargets.IgnorePlayers ) gun.Track( i, point, difficulty, dt, Roll, Fire );
			if ( !part.IsValid() ) continue;
			part.Hidden = gun.Inner;
			part.LocalPosition = gun.Position * PcMeshes.Scale;
			if ( !gun.Inner ) part.LocalRotation = Rotation.FromYaw( gun.Heading );
		}
		if ( oldCores > 0 && state.Cores == 0 ) core = Play( "falcoff", .125f );
		if ( state.NextVoice( dt ) is {} name )
		{
			voice?.Stop();
			voice = Play( name, 1 );
		}
		state.Battle( point, dt );
		if ( !started && SequenceActive )
		{
			first = Play( "falcoff", .125f );
			second = Play( "falcoff", .05f );
			third = Play( "falcoff", .025f );
		}
		for ( int i = 0; i < 12; i++ )
			if ( pieces[i].IsValid() ) pieces[i].Hidden = (state.Visibility & (1 << i)) == 0;
	}

	// PC 4992F0, 496B20. Sequential segment projections also feed TieF.
	internal static bool Project( ref Vector3 point, Vector3 start, Vector3 end, float radius )
	{
		var ab = end - start;
		static float Dot( Vector3 a, Vector3 b ) => (float)((double)a.x*b.x + (double)a.y*b.y + (double)a.z*b.z);
		float f = (float)Math.Clamp( ((double)Dot( point, ab ) - Dot( start, ab )) / Dot( ab, ab ), 0, 1 );
		var q = start + f * ab;
		var d = point - q;
		float square = Dot( d, d );
		if ( square == 0 ) square = .01f;
		if ( square >= radius * radius ) return false;
		double factor = radius / Math.Sqrt( square );
		point = new( (float)(q.x + ((double)point.x - q.x) * factor),
			(float)(q.y + ((double)point.y - q.y) * factor), (float)(q.z + ((double)point.z - q.z) * factor) );
		return true;
	}

	// 4993C0. Last vertical segment modifies point, but neither the
	// return flag nor bit 5 incorporates its result.
	internal static bool Station( ref Vector3 point, float scale, out int mask )
	{
		var initial = point;
		var center = new Vector3( 0, 0, -1548 );
		float r = 300 * scale;
		bool hit = Project( ref point, new( 5381, 3029, -1548 ), center, r );
		hit |= Project( ref point, new( 5321, -3146, -1548 ), center, r );
		hit |= Project( ref point, new( -5321, 3146, -1548 ), center, r );
		hit |= Project( ref point, new( -5381, -3029, -1548 ), center, r );
		hit |= Project( ref point, center, new( 0, 0, -1549 ), 715 * scale );
		Project( ref point, new( 0, 0, 2500 ), new( 0, 0, -3300 ), 600 * scale );
		mask = (initial - center).LengthSquared < 4000000 ? 16 :
			point.x > 0 ? (point.y > 0 ? 2 : 4) : (point.y > 0 ? 1 : 8);
		if ( hit ) mask |= 32;
		return hit;
	}

	protected override void OnDestroy()
	{
		voice?.Stop();
		core?.Stop();
		first?.Stop();
		second?.Stop();
		third?.Stop();
		Roll = null;
		Fire = null;
		pieces = null;
		targets = null;
		indicated = null;
	}
}
