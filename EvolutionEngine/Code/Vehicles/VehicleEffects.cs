using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>An effect with the place that the game gives it on something.</summary>
/// <param name="Bone">Null for the thing itself.</param>
internal sealed record PlacedEffect( string Path, string Bone = null, Transform? Offset = null )
{
	/// <param name="folder">What the path is relative to.</param>
	/// <returns>Null when it names no effect.</returns>
	public static PlacedEffect Read( string folder, PropertyNode node, string key = "Type", string boneKey = "BoneName" )
	{
		if ( node?[key]?.Value is not { } path || !PropertyNode.IsSet( path ) ) return null;
		var place = new Transform( FxSpace.Position( FxData.NumbersOf( node["LocalPosition"] ) ), FxSpace.Turn( FxData.NumbersOf( node["LocalRotation"] ) ) );
		return new( PackagesBin.ResolvePath( folder, path ), node[boneKey]?.Value is { } bone && PropertyNode.IsSet( bone ) ? bone : null, place );
	}

	/// <summary>The effects in a list of everything that the game attaches, which also has sounds, triggers and pieces of armour.</summary>
	public static PlacedEffect[] List( FxLibrary library, FxData entry, string key )
	{
		if ( entry is null ) return [];
		var (folder, items) = entry.List( key );
		return items.Select( x => Read( folder, x ) ).Where( x => x is not null && library.Find( x.Path )?.Kind is not (null or FxKind.Unknown or FxKind.Decoration) ).ToArray();
	}
}

/// <summary>Plays the effects of one vehicle, and ends those that would go on forever.</summary>
/// <param name="anchor">Has to know a place for every bone, because the game takes the object itself for those that it lacks.</param>
internal sealed class VehicleEffects( FxAnchor anchor )
{
	readonly Dictionary<PlacedEffect, FxPlayer> _lasting = [];

	/// <summary>Plays an effect for as long as something lasts.</summary>
	/// <param name="other">What it is attached to instead of the vehicle.</param>
	public void Keep( PlacedEffect effect, bool active, float intensity = 1, FxAnchor other = null )
	{
		if ( effect is null ) return;
		if ( !active )
		{
			if ( _lasting.Remove( effect, out var before ) && before.IsValid() ) before.Finish();
			return;
		}
		// Also remembers when there is nothing to show, to not try again every frame.
		if ( !_lasting.TryGetValue( effect, out var player ) ) _lasting[effect] = player = FxPlayer.Attach( other ?? anchor, effect.Path, effect.Bone, effect.Offset );
		if ( player.IsValid() ) player.Intensity = intensity;
	}

	/// <summary>Plays an effect once, which moves along.</summary>
	public void Attach( PlacedEffect effect )
	{
		if ( effect is not null ) FxPlayer.Attach( anchor, effect.Path, effect.Bone, effect.Offset );
	}

	/// <summary>Plays an effect once, which stays where the vehicle was.</summary>
	public void Leave( PlacedEffect effect )
	{
		if ( effect is null || !anchor.Root.IsValid() ) return;
		var place = (effect.Bone is null ? null : anchor.Bone?.Invoke( effect.Bone )) ?? anchor.Root.WorldTransform;
		FxPlayer.Play( anchor.Root.Scene, effect.Path, place.WithScale( 1 ).ToWorld( effect.Offset ?? global::Transform.Zero ) );
	}

	public void Stop()
	{
		foreach ( var player in _lasting.Values )
			if ( player.IsValid() ) player.Finish();
		_lasting.Clear();
	}
}

/// <summary>What only the driver sees around the camera at speed.</summary>
/// <param name="script">The parameters of the script that shows them in the game.</param>
internal sealed class SpeedEffects( VehicleEffects effects, PropertyNode script )
{
	readonly PlacedEffect _lines = PlacedEffect.Read( "/", script, "_localSpeedDeco" ), _dots = PlacedEffect.Read( "/", script, "_speedDotsType" );
	/// <summary>In metres per second.</summary>
	readonly float _threshold = script?["_speedDecoVisThreshold"]?.Number ?? 10;

	/// <param name="speed">In metres per second, like <paramref name="top"/>, the highest there is.</param>
	public void Update( CameraComponent camera, bool active, float speed, float top )
	{
		active &= camera.IsValid();
		var anchor = active ? new FxAnchor( camera.GameObject ) : null;
		effects.Keep( _dots, active, (speed / top).Clamp( 0, 1 ), anchor );
		effects.Keep( _lines, active && speed > _threshold, MathX.Remap( speed, _threshold, MathF.Max( top, _threshold + 1 ), 0.2f, 1 ), anchor );
	}
}

/// <summary>How much an engine shows, from 0 to 1. The game's scripts for this can't be read, so the numbers are a guess.</summary>
internal sealed class EnginePower
{
	const float Idle = 0.25f, Cruise = 0.6f;
	/// <summary>Per second.</summary>
	const float Change = 3;

	float _power;

	/// <param name="speed">As a fraction of the highest.</param>
	public float Update( JetState state, float speed )
	{
		float throttle = state switch { JetState.Off => 0, JetState.Idle => Idle, JetState.Thrust => 1, _ => Cruise };
		// Still fast after letting go.
		return _power = _power.Approach( state == JetState.Off ? 0 : MathF.Max( throttle, speed.Clamp( 0, 1 ) ), Time.Delta * Change );
	}
}
