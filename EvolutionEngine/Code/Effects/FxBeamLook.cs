using System;
using System.Runtime.CompilerServices;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>What all beams of one kind have in common. Lengths are in inches.</summary>
internal sealed class FxBeamLook
{
	const float Inches = ModelLoader.InchesPerMeter;
	/// <summary>A beam can go over a whole map, and this many pieces are enough to wave.</summary>
	const int MostSections = 128;

	static readonly ConditionalWeakTable<FxData, FxBeamLook> Looks = new();

	/// <summary>A wave along the beam. The frequency is in radians per metre, and the phase shift in radians per second.</summary>
	readonly record struct WaveData( float Frequency, float PhaseShift, Vector3 Amplitude, float RadiusAmplitude );

	/// <summary>A value that changes over the life of the beam.</summary>
	sealed class Change( PropertyNode node )
	{
		readonly float _duration = node["TimeLength"]?.Number ?? 1, _delay = node["Delay"]?.Number ?? 0;
		readonly float _base = node["BaseValue"]?.Number ?? 0, _multiplier = node["Multiplier"]?.Number ?? 1;
		readonly (float, float) _range = node["FadeRange"]?.Range ?? (0, 1);
		readonly FxCurve _curve = FxCurve.Read( node["FadeCurve"] );
		readonly bool _repeats = node["IsRepeating"]?.Number > 0, _endsBeam = node["DestroyWhenComplete"]?.Number > 0;

		public string Parameter { get; } = node["Parameter"]?.Value;
		public readonly bool IsRadius = node["IsRadius"]?.Number > 0;
		public readonly bool IsAmplitude = node["IsAmplitude"]?.Number > 0;
		public float Highest => MathF.Max( _base, _base + _multiplier );

		public bool IsOver( float age ) => _endsBeam && !_repeats && age >= _delay + _duration;

		public float At( float age )
		{
			float time = _duration > 0 ? MathF.Max( 0, age - _delay ) / _duration : 1;
			time = _repeats ? time - MathF.Floor( time ) : MathF.Min( time, 1 );
			return _base + _multiplier * (_curve?.At( time ) ?? FxBeamStrip.Envelope( time, _range ));
		}
	}

	/// <summary>Null when the game has no such material.</summary>
	public Material Material { get; }
	/// <summary>Where it ends when nothing else says it, from the object, or null.</summary>
	public Vector3? End { get; }
	/// <summary>0 for a beam that stays until it is finished.</summary>
	public (float Min, float Max) Lifespan { get; }
	public float MaxLength { get; }
	/// <summary>Inches per second, or 0 when it is there at once.</summary>
	public float GrowthRate { get; }
	/// <summary>The same for how it goes.</summary>
	public float RetractRate { get; }
	public int Planes { get; }
	public bool FacesCamera { get; }
	public float SectionLength { get; }
	public int MaxSections { get; }
	public (float Start, float End) FadeBetweenPoints { get; }
	/// <summary>How often the texture repeats over the width, and per inch or over the whole length.</summary>
	public Vector2 TextureScale { get; }
	public bool TextureFollowsLength { get; }
	public float TextureOffset { get; }
	/// <summary>How often the texture passes per second.</summary>
	public float TexturePan { get; }

	readonly float _radius, _taper, _taperDistance, _spread, _waveTaper, _waveTaperExponent;
	readonly bool _wavesAtEnds;
	readonly Color _tint;
	readonly WaveData[] _waves;
	readonly Change[] _changes;
	readonly Change _brightness, _opacity, _radiusChange, _amplitude;

	/// <summary>Returns null when there is nothing to show.</summary>
	public static FxBeamLook Of( WarframeMount mount, FxData data )
	{
		if ( !Looks.TryGetValue( data, out var look ) ) Looks.Add( data, look = new( mount, data ) );
		return look.Material is null ? null : look;
	}

	FxBeamLook( WarframeMount mount, FxData data )
	{
		_changes = data.List( "MaterialFade" ).Items.Select( x => new Change( x ) ).ToArray();
		_brightness = FindChange( "UnlitAtten" );
		_opacity = FindChange( "AlphaAtten" );
		_radiusChange = _changes.FirstOrDefault( x => x.IsRadius );
		_amplitude = _changes.FirstOrDefault( x => x.IsAmplitude );

		// Beams of a kind share a material with the highest values. Their vertices have how much is left of it.
		var parameters = data.MaterialParams();
		if ( _brightness is not null ) parameters["UnlitAtten"] = [_brightness.Highest];
		if ( _opacity is not null ) parameters["AlphaAtten"] = [_opacity.Highest];
		Material = data.Link( "Material" ) is { } path ? FxMaterials.Create( mount, path, parameters ) : null;
		_tint = FxData.ColorOf( data.Numbers( "Tint" ) ) ?? Color.White;

		End = data.Numbers( "EndPosition" ) is { Length: >= 3 } end ? FxSpace.Position( end ) : null;
		Lifespan = data.Range( "Lifespan" );
		MaxLength = data.Number( "MaxLength", 500 ) * Inches;
		GrowthRate = data.Number( "GrowthRate" ) * Inches;
		RetractRate = data.Number( "RetractRate" ) * Inches;
		Planes = ((int)data.Number( "NumPlanes", 1 )).Clamp( 1, 12 );
		FacesCamera = data.Is( "EyeAligned", true );
		SectionLength = MathF.Max( data.Number( "SectionLength", 1 ), 0.01f ) * Inches;
		MaxSections = ((int)data.Number( "MaxSections", MostSections )).Clamp( 1, MostSections );
		FadeBetweenPoints = data.Range( "FadeBetweenPoints", 0, 1 );

		TextureFollowsLength = data.Is( "NormalizedV" );
		TextureScale = new( data.Number( "TextureScaleU", 1 ), data.Number( "TextureScaleV", 1 ) / (TextureFollowsLength ? 1 : Inches) );
		TextureOffset = data.Number( "TextureOffsetV" );
		TexturePan = data.Number( "TexturePanRateV" );

		_radius = data.Number( "Radius", 0.1f ) * Inches;
		_taper = data.Number( "RadiusTaper", 1 );
		_taperDistance = data.Number( "RadiusTaperDist" ) * Inches;
		_spread = data.Number( "RadiusDistanceIncrease" );
		_waveTaper = data.Number( "WaveTaperDistance" ) * Inches;
		_waveTaperExponent = data.Number( "WaveTaperExponent", 1 );
		_wavesAtEnds = data.Is( "WaveAffectsEnds" );
		_waves = data.List( "Waves" ).Items.Select( x => new WaveData( x["Frequency"]?.Number ?? 0, x["PhaseShift"]?.Number ?? 0,
			FxSpace.Position( FxData.NumbersOf( x["Amplitude"] ) ), (x["RadiusAmplitude"]?.Number ?? 0) * Inches ) ).ToArray();
	}

	Change FindChange( string parameter ) => _changes.FirstOrDefault( x => x.Parameter == parameter && !x.IsRadius && !x.IsAmplitude && x.Highest > 0 );

	public bool IsOver( float age )
	{
		foreach ( var change in _changes )
			if ( change.IsOver( age ) ) return true;
		return false;
	}

	public Color ColorAt( float age )
	{
		var color = _tint;
		if ( _opacity is not null ) color.a *= _opacity.At( age ) / _opacity.Highest;
		if ( _brightness is null ) return color;
		float light = _brightness.At( age );
		// What gives no more light would be a black line.
		color.a *= light.Clamp( 0, 1 );
		return FxBeamStrip.Dim( color, light / _brightness.Highest );
	}

	/// <summary>Half the width.</summary>
	public float RadiusAt( float distance, float age )
	{
		float radius = (_radiusChange?.At( age ) * Inches ?? _radius) + distance * _spread;
		return distance < _taperDistance ? radius * MathX.Lerp( _taper, 1, distance / _taperDistance ) : radius;
	}

	/// <summary>How far the beam is from its line, in the directions of one that looks along it, and how much it is wider.</summary>
	public (Vector3 Offset, float Radius) Wave( float distance, float length, float age )
	{
		var offset = Vector3.Zero;
		float radius = 0, amount = _amplitude?.At( age ) ?? 1;
		foreach ( var wave in _waves )
		{
			float height = MathF.Sin( distance / Inches * wave.Frequency + age * wave.PhaseShift );
			offset += wave.Amplitude * height;
			radius += wave.RadiusAmplitude * height;
		}
		float toEnd = MathF.Min( distance, length - distance );
		if ( !_wavesAtEnds && toEnd <= _waveTaper ) amount *= _waveTaper > 0 && toEnd > 0 ? MathF.Pow( toEnd / _waveTaper, _waveTaperExponent ) : 0;
		return (offset * amount, radius * amount);
	}
}
