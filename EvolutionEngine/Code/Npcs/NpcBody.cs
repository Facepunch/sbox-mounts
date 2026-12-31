using System;

namespace EvolutionEngine;

/// <summary>The effects of an enemy itself: what is always on it, what comes out when it is hit, and its end.</summary>
internal sealed class NpcBody( WarframeMount mount, SoundSource source, FxAnchor anchor, string avatar, NpcDefinition definition )
{
	/// <summary>In seconds. The pellets of a shotgun arrive together, and fast guns hit more often than anyone can see.</summary>
	const float WoundPause = 0.08f, SoundPause = 0.12f, HeadPause = 0.5f, MarkPause = 0.4f;
	/// <summary>From how far wounds can be seen, in inches.</summary>
	const float Reach = 4000;
	/// <summary>In degrees.</summary>
	const float MarkSpread = 60;
	/// <summary>A bone that is further from the enemy than this has no place yet, in inches.</summary>
	const float LargestBody = 200;

	/// <summary>For all enemies together.</summary>
	static readonly Limit Wounds = new( 15 ), Sounds = new( 12 );

	readonly NpcBodyData _data = NpcBodyData.Find( mount, avatar );
	readonly VehicleEffects _effects = new( anchor );
	PlacedEffect[] _always;
	TimeSince _wounded = 100, _heard = 100, _headHit = 100, _marked = 100;

	/// <summary>How often something can happen each second.</summary>
	sealed class Limit( int perSecond )
	{
		float _second;
		int _count;

		public bool TryUse()
		{
			if ( RealTime.Now - _second is >= 1 or < 0 ) (_second, _count) = (RealTime.Now, 0);
			return _count++ < perSecond;
		}
	}

	/// <summary>Runs every frame while it lives.</summary>
	public void Update()
	{
		if ( _data is null ) return;
		// Each computer picks for itself which of them have what only some have.
		_always ??= _data.Always.Where( x => x.Chance >= 1 || Game.Random.Float( 1 ) < x.Chance ).Select( x => x.Effect ).ToArray();
		foreach ( var effect in _always ) _effects.Keep( effect, true );
	}

	/// <param name="direction">Where the shot or the blow went.</param>
	/// <param name="head">Whether it was hit in the head.</param>
	public void Hurt( Vector3 at, Vector3 direction, float damage, bool head )
	{
		if ( _data is null || damage <= 0 || !anchor.Root.IsValid() ) return;
		var scene = anchor.Root.Scene;
		if ( scene.Camera is { } camera && camera.WorldPosition.Distance( at ) > Reach ) return;

		var wound = head ? _data.Head : _data.Body;
		var outward = Rotation.LookAt( direction.IsNearZeroLength ? Vector3.Up : -direction );
		if ( _wounded > WoundPause && Wounds.TryUse() )
		{
			_wounded = 0;
			FxPlayer.Play( scene, wound.Effect, new Transform( at, outward ) );
			if ( _marked > MarkPause ) LeaveMark( wound, at, outward );
		}
		if ( _heard > SoundPause && Sounds.TryUse() )
		{
			_heard = 0;
			foreach ( var sound in wound.Sounds ) Sound.Play( sound.Event, at );
		}
		if ( !head || _headHit < HeadPause ) return;
		_headHit = 0;
		FxPlayer.Play( scene, _data.HeadEffect, new Transform( at, outward ) );
		if ( _data.HeadSound is { } crack && Sounds.TryUse() ) Sound.Play( crack.Event, at );
	}

	/// <summary>Leaves blood on the ground or a wall, if some is near where it goes.</summary>
	void LeaveMark( NpcWound wound, Vector3 at, Rotation outward )
	{
		if ( wound.Mark is null ) return;
		_marked = 0;
		var way = (outward * new Angles( Game.Random.Float( -MarkSpread, MarkSpread ), Game.Random.Float( -MarkSpread, MarkSpread ), 0 ).ToRotation()).Forward;
		var trace = anchor.Root.Scene.Trace.Ray( at, at + way * wound.MarkReach ).IgnoreGameObjectHierarchy( anchor.Root.Root ).IgnoreDynamic()
			.WithoutTags( "trigger", "player", "playercontroller", "playerclip", "npc", "ragdoll", "debris" ).Run();
		if ( trace.Hit && !trace.StartedSolid ) FxPlayer.Play( anchor.Root.Scene, wound.Mark, new Transform( trace.HitPosition, Rotation.LookAt( trace.Normal ) ) );
	}

	/// <summary>Once, on the body that stays behind.</summary>
	public void Die()
	{
		if ( _data is null ) return;
		if ( Sounds.TryUse() ) source.Play( _data.DeathSound );
		Leave( _data.Death );
		if ( _data.Bursts ) Leave( _data.End );
	}

	/// <summary>When the body that stayed behind disappears. One that burst is already gone.</summary>
	public void Vanish()
	{
		if ( _data is { Bursts: false } ) Leave( _data.End );
	}

	/// <summary>Plays effects that stay in the world without the body, together with their sounds.</summary>
	void Leave( PlacedEffect[] effects )
	{
		if ( effects is null || !anchor.Root.IsValid() ) return;
		var root = anchor.Root.WorldTransform;
		foreach ( var effect in effects )
		{
			// A lying body can be a few steps from where it died, and its bones point anywhere.
			var place = (effect.Bone ?? _data.Middle) is { } bone ? anchor.Bone( bone )?.Position ?? root.Position : root.Position;
			if ( place.Distance( root.Position ) > LargestBody ) place = root.Position;
			FxPlayer.Play( anchor.Root.Scene, effect.Path, new Transform( place + root.Rotation * (effect.Offset?.Position ?? default), root.Rotation ), playSounds: true );
		}
	}

	public void Stop() => _effects.Stop();
}
