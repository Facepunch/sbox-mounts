using System;

namespace EvolutionEngine;

/// <summary>The effects of a K-Drive.</summary>
internal sealed class BoardEffects
{
	readonly VehicleEffects _effects;
	readonly SpeedEffects _speed;
	readonly EnginePower _power = new();
	readonly PlacedEffect[] _engine;
	/// <summary>What the board blows up from the ground.</summary>
	readonly PlacedEffect[] _dust;
	/// <summary>How much dust there is without any speed.</summary>
	readonly float _leastDust;
	readonly PlacedEffect _boost, _land, _landHard, _explosion;
	readonly float _boostPause;
	/// <summary>The least speed for each of the landings, in metres per second.</summary>
	readonly (float Soft, float Hard) _landSpeeds;

	bool _boosted;
	TimeSince _boostStarted = 100;

	/// <param name="path">The entry of the board in Packages.bin.</param>
	/// <param name="jetPack">The entry of its engine.</param>
	public BoardEffects( FxLibrary library, FxAnchor anchor, string path, string jetPack )
	{
		_effects = new( anchor );
		var board = library.Find( path );
		_engine = PlacedEffect.List( library, board, "AutoSimChildren" );
		_dust = PlacedEffect.List( library, board, "MountedEffects" );
		_leastDust = _dust.Select( x => library.Find( x.Path ).Number( "EmissionScaleBase", 1 ) ).FirstOrDefault( 1 );
		_speed = new( _effects, _engine.Select( x => library.Find( x.Path )["ScriptInstance"] ).FirstOrDefault( x => x is not null ) );
		_explosion = PlacedEffect.Read( "/", board?["OnDeathScript"], "_explosionFx" );
		var controller = library.Find( board?.Link( "MotionControllerType" ) );
		_boost = PlacedEffect.Read( "/", controller?["AfterburnerEffect"] );
		_boostPause = library.Find( jetPack )?.Number( "ThrustStartTriggerCooldown" ) ?? 0;
		_land = controller?.Link( "LandingEffect" ) is { } soft ? new( soft ) : null;
		_landHard = controller?.Link( "LandingEffectHeavy" ) is { } hard ? new( hard ) : _land;
		_landSpeeds = controller?.Range( "LandingRequiredSpeed" ) ?? default;
	}

	/// <param name="own">Whether the player at this computer rides.</param>
	/// <param name="speed">In metres per second, like <paramref name="top"/>, the highest there is.</param>
	public void Update( JetState state, bool own, float speed, float top, CameraComponent camera )
	{
		bool active = state != JetState.Off;
		float power = _power.Update( state, speed / top );
		foreach ( var effect in _engine ) _effects.Keep( effect, active, power );
		foreach ( var effect in _dust ) _effects.Keep( effect, active, _leastDust + (1 - _leastDust) * (speed / top).Clamp( 0, 1 ) );
		_speed.Update( camera, active && own, speed, top );

		bool boosts = state == JetState.Thrust;
		if ( boosts && !_boosted && _boostStarted > _boostPause )
		{
			_boostStarted = 0;
			_effects.Attach( _boost );
		}
		_boosted = boosts;
	}

	/// <param name="speed">How fast it came down, in metres per second.</param>
	public void Land( float speed )
	{
		if ( speed >= _landSpeeds.Soft ) _effects.Leave( speed >= _landSpeeds.Hard ? _landHard : _land );
	}

	public void Explode() => _effects.Leave( _explosion );
	public void Stop() => _effects.Stop();
}

/// <summary>The effects of an Archwing.</summary>
internal sealed class WingEffects
{
	/// <summary>Has the effect of a boost for all of them in the open world.</summary>
	const string Controller = "/Lotus/Types/Game/LotusGroundFlightMotionController";
	/// <summary>Turns a caster to the ground, as the game does it for its other flying vehicles.</summary>
	static readonly Transform Down = new( default, FxSpace.Turn( [0.70710677f, 0, 0, 0.70710677f] ) );

	readonly VehicleEffects _effects;
	readonly SpeedEffects _speed;
	readonly EnginePower _power = new();
	readonly PlacedEffect[] _engine;
	readonly PlacedEffect _dust, _boost, _removal;
	/// <summary>The dust is below the pilot, however they lean.</summary>
	readonly FxAnchor _upright;

	bool _boosted;

	/// <param name="path">The entry of the Archwing in Packages.bin.</param>
	/// <param name="jetPack">The entry of its engine.</param>
	public WingEffects( FxLibrary library, FxAnchor anchor, GameObject upright, string path, string jetPack )
	{
		_effects = new( anchor );
		_upright = new( upright );
		var pack = library.Find( jetPack );
		_engine = PlacedEffect.List( library, pack, "AutoSimChildren" );
		_removal = PlacedEffect.Read( "/", pack?["DestroyEffectType"] );
		_boost = PlacedEffect.Read( "/", library.Find( Controller )?["AfterburnerEffect"] );
		var script = library.Find( path )?["EnabledScript"];
		_speed = new( _effects, script );
		_dust = PlacedEffect.Read( "/", script, "_dustCaster" ) is { } dust ? dust with { Offset = Down } : null;
	}

	/// <param name="own">Whether the player at this computer flies.</param>
	/// <param name="speed">In metres per second, like <paramref name="top"/>, the highest there is.</param>
	public void Update( JetState state, bool own, float speed, float top, CameraComponent camera )
	{
		bool active = state != JetState.Off;
		float power = _power.Update( state, speed / top );
		foreach ( var effect in _engine ) _effects.Keep( effect, active, power );
		_effects.Keep( _dust, active, 1, _upright );
		_speed.Update( camera, active && own, speed, top );
		if ( state == JetState.Thrust && !_boosted ) _effects.Attach( _boost );
		_boosted = state == JetState.Thrust;
	}

	/// <summary>For when the pilot takes the wings off.</summary>
	public void Remove() => _effects.Leave( _removal );
	public void Stop() => _effects.Stop();
}
