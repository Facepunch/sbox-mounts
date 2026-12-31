using System;

namespace EvolutionEngine;

public sealed partial class FxParticles
{
	/// <summary>The speed at which a caster makes the most, in inches per second.</summary>
	const float FullCastSpeed = 20 * InchesPerMeter;

	/// <summary>A system that plays another effect on the ground below it, by the material of the ground.</summary>
	sealed record Caster( FxContext Context, Dictionary<string, string> Effects, float Distance, float PushOut, float Push, float LongestPush, bool FollowsSpeed, float LeastRate );

	Caster _caster;
	GameObject _castRoot;
	FxPlayer _cast;
	string _castPath;

	bool IsCasterDone => _finished && (!_cast.IsValid() || _cast.IsDone);

	bool SetupCaster( FxContext context, FxData data )
	{
		var effects = new Dictionary<string, string>();
		foreach ( var material in new[] { "DEFAULT", "STONE", "DIRT", "FLUID", "SNOW", "ICE", "METAL", "WOOD", "GLASS", "TEXTILE", "BRICK", "FLESH" } )
			if ( data.Link( $"Effect:{material}" ) is { } path && context.Library.Find( path ) is not null ) effects[material] = path;
		if ( effects.Count == 0 ) return false;

		_caster = new( context, effects, data.Number( "CastDistance", 4 ) * InchesPerMeter, data.Number( "PushOut" ) * InchesPerMeter,
			data.Number( "VelocityPushDistance" ), data.Number( "MaxVelocityPushDistance" ) * InchesPerMeter, data.Is( "VelocityAffectsEmissionRates" ), data.Number( "EmissionScaleBase", 1 ) );
		_castRoot = new GameObject( GameObject, true, "Cast" ) { NetworkMode = NetworkMode.Never };
		_castRoot.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.Hidden;
		_lastPosition = WorldPosition;
		return true;
	}

	void UpdateCaster()
	{
		if ( _finished || !_castRoot.IsValid() || Time.Delta <= 0 ) return;
		var position = WorldPosition;
		var moved = position - _lastPosition;
		_lastPosition = position;
		if ( moved.Length > LongestStep ) moved = default;
		var velocity = moved / Time.Delta;

		// Only terrain counts, not the vehicle that this is attached to.
		var trace = Scene.Trace.Ray( position, position + Vector3.Down * _caster.Distance ).WithoutTags( "trigger", "player" ).IgnoreDynamic().IgnoreKeyframed().Run();
		string path = null;
		if ( trace.Hit )
		{
			// Fast ones are ahead of themselves, because what they make stays behind.
			var ahead = (velocity * _caster.Push).ClampLength( _caster.LongestPush );
			ahead -= trace.Normal * ahead.Dot( trace.Normal );
			_castRoot.WorldPosition = trace.HitPosition + trace.Normal * _caster.PushOut + ahead;
			_castRoot.WorldRotation = Rotation.LookAt( trace.Normal, velocity.Length > 10 ? velocity : WorldRotation.Forward );
			path = _caster.Effects.GetValueOrDefault( SurfaceSounds.MaterialOf( trace.Surface ) ?? "DEFAULT" ) ?? _caster.Effects.GetValueOrDefault( "DEFAULT" );
		}
		if ( path != _castPath )
		{
			_cast?.Finish();
			_castPath = path;
			_cast = path is null ? null : FxPlayer.Attach( new FxAnchor( _castRoot ), path, scale: _caster.Context.Scale );
		}
		if ( !_cast.IsValid() ) return;
		float speed = _caster.FollowsSpeed ? MathX.Lerp( _caster.LeastRate, 1, Math.Clamp( velocity.Length / FullCastSpeed, 0, 1 ) ) : 1;
		_cast.Intensity = Intensity * speed;
	}
}
