namespace EvolutionEngine;

/// <summary>
/// One bullet on its way to what it hit. The engine makes one of these for each pellet, on every computer, in place of its own tracer.
/// It also swaps the engine's impact for that of the game, because the weapons of the Sandbox game always make their own.
/// </summary>
public sealed class GunShot : Component, ITargetedEffect
{
	/// <summary>The engine's impact is right where the bullet hit, in units.</summary>
	const float Tolerance = 4;

	/// <summary>The weapon's entry in Packages.bin.</summary>
	[Property] public string GamePath { get; set; }

	WeaponEffects _effects;
	WeaponElement _weapon;
	Vector3 _from, _target, _normal;
	GameObject _hit;
	Surface _surface;
	/// <summary>Whether something was hit that the game has an effect for.</summary>
	bool _hasEffect;
	bool _isAimed, _isFlying, _hasStart;
	TimeUntil _arrival;

	void ITargetedEffect.SetStartPoint( SceneAnchor start ) => (_from, _hasStart) = (start.Position, true);

	void ITargetedEffect.SetTarget( SceneAnchor target )
	{
		if ( Application.IsDedicatedServer || _isAimed || WeaponEffects.Find( GamePath ) is not { } effects ) return;
		(_effects, _target, _isAimed) = (effects, target.Position, true);
		FindHit();
	}

	/// <summary>The engine only says where the bullet went, so this looks at what is there.</summary>
	void FindHit()
	{
		var way = (_target - WorldPosition).Normal;
		if ( way.IsNearZeroLength ) return;
		var trace = Scene.Trace.Ray( _target - way * 8, _target + way * 4 ).UseHitboxes().WithoutTags( "trigger", "playerclip" ).Run();
		if ( !trace.Hit || trace.StartedSolid ) return;
		(_hit, _surface, _normal) = (trace.GameObject, trace.Surface, trace.Normal);
		var (impact, mark) = _effects.HitOn( WeaponEffects.MaterialOf( _surface, _hit ) );
		_hasEffect = impact;
		if ( impact ) RemoveImpact( mark );
	}

	/// <param name="mark">Whether to also remove the hole in the surface.</param>
	void RemoveImpact( bool mark )
	{
		string particles = null, hole = null;
		for ( var surface = _surface; surface is not null; surface = surface.GetBaseSurface() )
		{
			particles ??= SourceOf( surface.PrefabCollection.BulletImpact );
			hole ??= SourceOf( surface.PrefabCollection.BulletImpactDecal );
			if ( surface == surface.GetBaseSurface() ) break;
		}
		foreach ( var effect in Scene.GetAllComponents<TemporaryEffect>() )
		{
			if ( effect.GameObject.PrefabInstanceSource is { } source && (source == particles || (mark && source == hole)) && effect.WorldPosition.Distance( _target ) < Tolerance ) effect.GameObject.Destroy();
		}
	}

	static string SourceOf( GameObject prefab ) => (prefab as PrefabScene)?.Source?.ResourcePath;

	protected override void OnUpdate()
	{
		if ( !Active ) return;
		if ( !_isAimed )
		{
			GameObject.Destroy();
			return;
		}
		if ( !_isFlying ) Fly();
		if ( _arrival > 0 ) return;
		if ( _hit is null || _hit.IsValid() ) Hit();
		GameObject.Destroy();
	}

	void Fly()
	{
		_isFlying = true;
		if ( !_hasStart ) _from = WorldPosition;
		_weapon = WeaponElement.At( Scene, GamePath, _from );
		if ( _effects.Tracer is { } tracer )
		{
			FxTracer.Play( Scene, tracer, _from, _target );
			// Crossbow bolts take a while, and only show their hit when they are there.
			_arrival = tracer.FlightTime( _from.Distance( _target ) );
		}
		// What was hit can move until then.
		if ( _hit.IsValid() ) (_target, _normal) = (_hit.WorldTransform.PointToLocal( _target ), _hit.WorldTransform.NormalToLocal( _normal ));
	}

	void Hit()
	{
		var (position, normal) = _hit is null ? (_target, _normal) : (_hit.WorldTransform.PointToWorld( _target ), _hit.WorldTransform.NormalToWorld( _normal ));
		if ( _weapon.IsValid() ) _weapon.Strike( _hit, position, _surface );
		if ( _hasEffect ) FxPlayer.Hit( Scene, _effects.Hit, position, normal, _surface, _hit );
	}
}
