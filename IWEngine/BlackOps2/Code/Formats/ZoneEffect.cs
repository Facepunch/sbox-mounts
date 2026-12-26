using System;
using System.Linq;

namespace BlackOps2.Formats;

/// <summary>What the particles of an element are.</summary>
public enum EffectShape { Billboard, Oriented, Rotated, Tail, Line, Trail, Cloud, Model, OmniLight, SpotLight, Sound, Mark, Runner }

[Flags]
public enum EffectFlags : uint
{
	SpawnRelative = 0x2, OffsetSphere = 0x10, OffsetCylinder = 0x20, RunRelativeToSpawn = 0x40, RunRelativeToEffect = 0x80,
	Collides = 0x200, DiesOnTouch = 0x400,
	HasGravity = 0x4000000, UnevenScale = 0x10000000
}

/// <summary>A random number from a start, up to a start and a width.</summary>
public readonly record struct EffectRange( float Base, float Width )
{
	public float At( float random ) => Base + Width * random;
}

/// <summary>How fast particles go at one moment, and how far they got. Both are the least, and how much more it can be.</summary>
public readonly record struct EffectMotion( float[] Speed, float[] SpeedWidth, float[] Way, float[] WayWidth );

/// <summary>What particles look like at one moment. Colours are red, green, blue and alpha, from 0 to 1.</summary>
public readonly record struct EffectLook( float[] Color, float Turn, float Turned, float Width, float Height, float Scale );

/// <summary>One kind of particle in an effect.</summary>
public sealed class ZoneEffectElement
{
	public EffectFlags Flags;
	public EffectShape Shape;
	/// <summary>Milliseconds between particles and how many there are, or the least number and how many more.</summary>
	public int SpawnA, SpawnB;
	public EffectRange SpawnRange, FadeIn, FadeOut, Delay, Life, OffsetRadius, OffsetHeight, Rotation, Gravity, Bounce, EmitDistance;
	public EffectRange[] Origin, Angles, Spin;
	/// <summary>Pictures in one image: which comes first, how fast they change, and how many there are.</summary>
	public int AtlasBehavior, AtlasStart, AtlasFps, AtlasLoops, AtlasColumns, AtlasRows, AtlasCount;
	/// <summary>In equal steps over a particle's life.</summary>
	public EffectMotion[] LocalMotion = [], WorldMotion = [];
	/// <summary>In equal steps over a particle's life: the least, and how much more it can be.</summary>
	public (EffectLook Base, EffectLook Width)[] Looks = [];
	public ZoneMaterial[] Materials = [];
	public string[] Names = [];
	public string OnImpact, OnDeath, Emitted, Attached, Sound;
	public float PivotX, PivotY;
	public int SortOrder;
}

/// <summary>An effect of the game: everything that flies around when something happens.</summary>
public sealed class ZoneEffect
{
	const int ElementSize = 292, MotionSize = 96, LookSize = 48;

	public string Name;
	/// <summary>The first ones keep coming, the next come once, and the last come from other particles.</summary>
	public int Looping, OneShot, Emitted;
	public ZoneEffectElement[] Elements = [];

	internal static ZoneEffect Read( Zone zone, ZonePtr at )
	{
		var effect = new ZoneEffect { Name = zone.String( at ), Looping = zone.U16( at.At( 8 ) ), OneShot = zone.U16( at.At( 10 ) ), Emitted = zone.U16( at.At( 12 ) ) };
		if ( zone.Pointer( at.At( 28 ) ) is not { } elements ) return effect;
		effect.Elements = Enumerable.Range( 0, effect.Looping + effect.OneShot + effect.Emitted ).Select( i => ReadElement( zone, elements.At( i * ElementSize ) ) ).ToArray();
		return effect;
	}

	static ZoneEffectElement ReadElement( Zone zone, ZonePtr at )
	{
		int Int( int offset ) => (int)zone.U32( at.At( offset ) );
		EffectRange Range( int offset ) => new( zone.F32( at.At( offset ) ), zone.F32( at.At( offset + 4 ) ) );
		EffectRange Time( int offset ) => new( Int( offset ) / 1000f, Int( offset + 4 ) / 1000f );
		EffectRange[] Three( int offset ) => [Range( offset ), Range( offset + 8 ), Range( offset + 16 )];

		int visuals = zone.U8( at.At( 185 ) ), moves = zone.U8( at.At( 186 ) ), looks = zone.U8( at.At( 187 ) );
		var element = new ZoneEffectElement
		{
			Flags = (EffectFlags)zone.U32( at ),
			Shape = (EffectShape)zone.U8( at.At( 184 ) ),
			SpawnA = Int( 4 ),
			SpawnB = Int( 8 ),
			SpawnRange = Range( 12 ),
			FadeIn = Range( 20 ),
			FadeOut = Range( 28 ),
			Delay = Time( 40 ),
			Life = Time( 48 ),
			Origin = Three( 56 ),
			OffsetRadius = Range( 80 ),
			OffsetHeight = Range( 88 ),
			Angles = Three( 96 ),
			Spin = Three( 120 ),
			Rotation = Range( 144 ),
			Gravity = Range( 156 ),
			Bounce = Range( 164 ),
			EmitDistance = Range( 236 ),
			AtlasBehavior = zone.U8( at.At( 172 ) ),
			AtlasStart = zone.U8( at.At( 173 ) ),
			AtlasFps = zone.U8( at.At( 174 ) ),
			AtlasLoops = zone.U8( at.At( 175 ) ),
			AtlasColumns = zone.U8( at.At( 176 ) ),
			AtlasRows = zone.U8( at.At( 177 ) ),
			AtlasCount = zone.U16( at.At( 178 ) ),
			OnImpact = zone.String( at.At( 224 ) ),
			OnDeath = zone.String( at.At( 228 ) ),
			Emitted = zone.String( at.At( 232 ) ),
			Attached = zone.String( at.At( 252 ) ),
			SortOrder = zone.U8( at.At( 260 ) ),
			Sound = zone.String( at.At( 280 ) ),
			PivotX = zone.F32( at.At( 284 ) ),
			PivotY = zone.F32( at.At( 288 ) )
		};
		if ( zone.Pointer( at.At( 188 ) ) is { } motion )
			(element.LocalMotion, element.WorldMotion) = (ReadMotion( zone, motion, moves + 1 ), ReadMotion( zone, motion.At( MotionSize / 2 ), moves + 1 ));
		if ( zone.Pointer( at.At( 192 ) ) is { } look )
			element.Looks = Enumerable.Range( 0, looks + 1 ).Select( i => look.At( i * LookSize ) ).Select( x => (ReadLook( zone, x ), ReadLook( zone, x.At( LookSize / 2 ) )) ).ToArray();

		if ( visuals == 0 ) return element;
		bool marks = element.Shape == EffectShape.Mark;
		if ( (marks || visuals > 1 ? zone.Pointer( at.At( 196 ) ) : at.At( 196 )) is not { } list ) return element;
		var slots = Enumerable.Range( 0, visuals ).Select( i => list.At( i * (marks ? 8 : 4) ) ).ToArray();
		switch ( element.Shape )
		{
			case EffectShape.Model: element.Names = slots.Select( x => zone.AssetAt<ZoneModel>( x )?.Name?.TrimStart( ',' ) ).Where( x => x is not null ).ToArray(); break;
			case EffectShape.Runner or EffectShape.Sound: element.Names = slots.Select( zone.String ).ToArray(); break;
			case EffectShape.OmniLight or EffectShape.SpotLight: break;
			default: element.Materials = slots.Select( x => zone.AssetAt<ZoneMaterial>( x ) ).Where( x => x is not null ).ToArray(); break;
		}
		return element;
	}

	static float[] Vector( Zone zone, ZonePtr at ) => [zone.F32( at ), zone.F32( at.At( 4 ) ), zone.F32( at.At( 8 ) )];
	static EffectMotion ReadMotion( Zone zone, ZonePtr at ) => new( Vector( zone, at ), Vector( zone, at.At( 12 ) ), Vector( zone, at.At( 24 ) ), Vector( zone, at.At( 36 ) ) );
	static EffectMotion[] ReadMotion( Zone zone, ZonePtr at, int count ) => Enumerable.Range( 0, count ).Select( i => ReadMotion( zone, at.At( i * MotionSize ) ) ).ToArray();
	static EffectLook ReadLook( Zone zone, ZonePtr at ) => new( Enumerable.Range( 0, 4 ).Select( i => zone.U8( at.At( i ) ) / 255f ).ToArray(),
		zone.F32( at.At( 4 ) ), zone.F32( at.At( 8 ) ), zone.F32( at.At( 12 ) ), zone.F32( at.At( 16 ) ), zone.F32( at.At( 20 ) ) );
}
