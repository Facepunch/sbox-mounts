using System;
using System.Runtime.CompilerServices;

namespace EvolutionEngine;

/// <summary>What all trails of one kind have in common. Lengths are in inches.</summary>
internal sealed class FxTrailLook
{
	/// <summary>More than this many points for each trail are not worth it.</summary>
	const int MaxPoints = 64;
	const float ShortestInterval = 1 / 90f;
	/// <summary>What most trails have, for the few that don't say it.</summary>
	const float DefaultEdgeTime = 0.5f;

	static readonly ConditionalWeakTable<FxData, FxTrailLook> Looks = new();

	/// <summary>Null when the game has no such material, or it only distorts.</summary>
	public Material Material { get; }
	/// <summary>How long a point lives, in seconds.</summary>
	public float EdgeTime { get; }
	/// <summary>From one edge to the other, up from the object.</summary>
	public float Length { get; }
	/// <summary>Whether the object is halfway between the edges instead of at the lower one.</summary>
	public bool Centered { get; }
	public bool IgnoresRotation { get; }
	public float EaseInTime { get; }
	/// <summary>How long the whole trail takes to go when it is finished, or 0 when it only gets old.</summary>
	public float FadeOutTime { get; }
	public (float Min, float Max) Lifespan { get; }
	public float MoveEpsilon { get; }
	/// <summary>The least time between two points.</summary>
	public float PointInterval { get; }
	/// <summary>How many pieces there are between two points.</summary>
	public int Subdivision { get; }
	/// <summary>How a point moves after it is made, in the directions of the object.</summary>
	public Vector3 Velocity { get; }
	public Vector3 Acceleration { get; }
	/// <summary>Whether the texture goes once over the length of the trail, instead of being fixed to the world.</summary>
	public bool TextureFollowsLife { get; }
	/// <summary>How often the texture repeats per inch.</summary>
	public float TextureScale { get; }
	public (float Min, float Max) TextureOffset { get; }

	readonly Color _start, _end;
	readonly float _sharpness;

	/// <summary>Returns null when there is nothing to show.</summary>
	public static FxTrailLook Of( WarframeMount mount, FxData data )
	{
		if ( !Looks.TryGetValue( data, out var look ) ) Looks.Add( data, look = new( mount, data ) );
		return look.Material is null || look.Length <= 0 || look.EdgeTime <= 0 ? null : look;
	}

	FxTrailLook( WarframeMount mount, FxData data )
	{
		const float inches = ModelLoader.InchesPerMeter;
		// Many blades have a second trail that only bends what is behind it, which would be solid white.
		bool isDistortion = data.Is( "DistortionEffect" ) && !data.Is( "VisibleDistortion" );
		Material = !isDistortion && data.Link( "Material" ) is { } path ? FxMaterials.Create( mount, path, data.MaterialParams() ) : null;
		EdgeTime = data.Number( "EdgeTime", DefaultEdgeTime );
		Length = data.Number( "Length" ) * inches;
		Centered = data.Is( "Centered" );
		IgnoresRotation = data.Is( "IgnoreParentRotation" );
		EaseInTime = data.Number( "EaseInRate" );
		FadeOutTime = data.Number( "FadeOutTime" );
		Lifespan = data.Range( "Lifespan" );
		MoveEpsilon = data.Number( "MoveEpsilon" ) * inches;
		PointInterval = MathF.Max( ShortestInterval, EdgeTime / MaxPoints );
		Subdivision = ((int)data.Number( "Subdivision", 1 )).Clamp( 1, 8 );
		Velocity = FxSpace.Position( data.Numbers( "InitialVelocity" ) );
		Acceleration = FxSpace.Position( data.Numbers( "ExternalAcceleration" ) );
		TextureFollowsLife = data.Is( "NormalizedUvOverLife" );
		TextureScale = data.Number( "TextureScale", 1 ) / inches;
		TextureOffset = data.Range( "TextureOffset" );

		_start = FxData.ColorOf( data.Numbers( "Tint" ) ) ?? Color.White;
		_end = data.Is( "TintOverLife" ) ? FxData.ColorOf( data.Numbers( "EndTint" ) ) ?? _start : _start;
		_sharpness = data.Number( "TintOverLifeSharpness", 1 );
		// The colours are those of the material then.
		if ( data.Is( "TintOnlyAlpha" ) ) (_start, _end) = (Color.White.WithAlpha( _start.a ), Color.White.WithAlpha( _end.a ));
	}

	/// <param name="life">0 is new, and 1 is as old as it gets.</param>
	public Color ColorAt( float life ) => _start == _end ? _start : Color.Lerp( _start, _end, MathF.Pow( life, _sharpness ) );
}
