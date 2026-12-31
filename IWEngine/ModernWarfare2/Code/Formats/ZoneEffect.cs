using System;
using System.Linq;

namespace ModernWarfareTwo.Formats;

/// <summary>What the particles of an element are.</summary>
public enum EffectShape { Billboard, Oriented, Tail, Trail, Cloud, Model, OmniLight, SpotLight, Sound, Mark, Runner, /* Not one of the game's: a bullet */ Line = 100 }

[Flags]
public enum EffectFlags : uint
{
	SpawnRelative = 0x2, OffsetSphere = 0x10, OffsetCylinder = 0x20, RunRelativeToSpawn = 0x40, RunRelativeToEffect = 0x80,
	Collides = 0x100, DiesOnTouch = 0x200,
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
	public EffectTrail Trail;
	public int AtlasBehavior, AtlasStart, AtlasFps, AtlasLoops, AtlasColumns, AtlasRows, AtlasCount;
	/// <summary>In equal steps over a particle's life.</summary>
	public EffectMotion[] LocalMotion = [], WorldMotion = [];
	/// <summary>In equal steps over a particle's life: the least, and how much more it can be.</summary>
	public (EffectLook Base, EffectLook Width)[] Looks = [];
	public ZoneMaterial[] Materials = [];
	public string[] Names = [];
	public string OnImpact, OnDeath, Emitted;
	public int SortOrder;
}

/// <summary>An effect of the game: everything that flies around when something happens.</summary>
public sealed class ZoneEffect
{
	const int ElementSize = 288, MotionSize = 96, LookSize = 48;

	/// <summary>The game's own order of <see cref="EffectShape"/>. It draws two more kinds of sparks, which are close enough to tails.</summary>
	static readonly EffectShape[] Shapes = [EffectShape.Billboard, EffectShape.Oriented, EffectShape.Tail, EffectShape.Trail, EffectShape.Cloud, EffectShape.Tail, EffectShape.Tail,
		EffectShape.Model, EffectShape.OmniLight, EffectShape.SpotLight, EffectShape.Sound, EffectShape.Mark, EffectShape.Runner];

	public string Name;
	/// <summary>The first ones keep coming, the next come once, and the last come from other particles.</summary>
	public int Looping, OneShot, Emitted;
	public ZoneEffectElement[] Elements = [];

	internal static ZoneEffect Read( Zone zone, ZonePtr at )
	{
		var effect = new ZoneEffect { Name = zone.String( at ), Looping = (int)zone.U32( at.At( 20 ) ), OneShot = (int)zone.U32( at.At( 24 ) ), Emitted = (int)zone.U32( at.At( 28 ) ) };
		if ( zone.Pointer( at.At( 32 ) ) is not { } elements ) return effect;
		effect.Elements = Enumerable.Range( 0, effect.Looping + effect.OneShot + effect.Emitted ).Select( i => ReadElement( zone, elements.At( i * ElementSize ) ) ).ToArray();
		return effect;
	}

	static ZoneEffectElement ReadElement( Zone zone, ZonePtr at )
	{
		int Int( int offset ) => (int)zone.U32( at.At( offset ) );
		string Text( int offset ) => zone.String( at.At( offset ) ) is { Length: > 0 } text ? text.TrimStart( ',' ) : null;
		EffectRange Range( int offset ) => new( zone.F32( at.At( offset ) ), zone.F32( at.At( offset + 4 ) ) );
		EffectRange Time( int offset ) => new( Int( offset ) / 1000f, Int( offset + 4 ) / 1000f );
		EffectRange[] Three( int offset ) => [Range( offset ), Range( offset + 8 ), Range( offset + 16 )];

		int visuals = zone.U8( at.At( 177 ) ), moves = zone.U8( at.At( 178 ) ), looks = zone.U8( at.At( 179 ) );
		var element = new ZoneEffectElement
		{
			Flags = (EffectFlags)zone.U32( at ),
			Shape = Shapes[Math.Min( zone.U8( at.At( 176 ) ), Shapes.Length - 1 )],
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
			Gravity = Range( 152 ),
			Bounce = Range( 160 ),
			EmitDistance = Range( 256 ),
			AtlasBehavior = zone.U8( at.At( 168 ) ),
			AtlasStart = zone.U8( at.At( 169 ) ),
			AtlasFps = zone.U8( at.At( 170 ) ),
			AtlasLoops = zone.U8( at.At( 171 ) ),
			AtlasColumns = zone.U8( at.At( 172 ) ),
			AtlasRows = zone.U8( at.At( 173 ) ),
			AtlasCount = zone.U16( at.At( 174 ) ),
			OnImpact = Text( 232 ),
			OnDeath = Text( 240 ),
			Emitted = Text( 248 ),
			SortOrder = zone.U8( at.At( 280 ) )
		};
		if ( zone.Pointer( at.At( 184 ) ) is { } motion )
			(element.LocalMotion, element.WorldMotion) = (ReadMotion( zone, motion, moves + 1 ), ReadMotion( zone, motion.At( MotionSize / 2 ), moves + 1 ));
		if ( zone.Pointer( at.At( 192 ) ) is { } look )
			element.Looks = Enumerable.Range( 0, looks + 1 ).Select( i => look.At( i * LookSize ) ).Select( x => (ReadLook( zone, x ), ReadLook( zone, x.At( LookSize / 2 ) )) ).ToArray();

		if ( element.Shape == EffectShape.Trail && zone.Pointer( at.At( 272 ) ) is { } trail ) element.Trail = ReadTrail( zone, trail );
		if ( visuals == 0 ) return element;
		bool marks = element.Shape == EffectShape.Mark;
		if ( (marks || visuals > 1 ? zone.Pointer( at.At( 200 ) ) : at.At( 200 )) is not { } list ) return element;
		var slots = Enumerable.Range( 0, visuals ).Select( i => list.At( i * (marks ? 16 : 8) ) ).ToArray();
		switch ( element.Shape )
		{
			case EffectShape.Model: element.Names = slots.Select( x => zone.AssetAt<ZoneModel>( x )?.Name?.TrimStart( ',' ) ).Where( x => x is not null ).ToArray(); break;
			case EffectShape.Runner or EffectShape.Sound: element.Names = slots.Select( x => zone.String( x ).TrimStart( ',' ) ).Where( x => x.Length > 0 ).ToArray(); break;
			case EffectShape.OmniLight or EffectShape.SpotLight: break;
			default: element.Materials = slots.Select( x => zone.AssetAt<ZoneMaterial>( x ) ).Where( x => x is not null ).ToArray(); break;
		}
		return element;
	}

	/// <summary>The cut through a trail, two corners for every flat piece.</summary>
	static EffectTrail ReadTrail( Zone zone, ZonePtr at )
	{
		int corners = (int)zone.U32( at.At( 20 ) ), ends = (int)zone.U32( at.At( 32 ) );
		if ( zone.Pointer( at.At( 24 ) ) is not { } corner || zone.Pointer( at.At( 40 ) ) is not { } end ) return null;
		TrailPart Corner( int i )
		{
			var x = corner.At( zone.U16( end.At( i * 2 ) ) % Math.Max( 1, corners ) * 20 );
			return new( zone.F32( x ), zone.F32( x.At( 4 ) ), zone.F32( x.At( 16 ) ) );
		}
		return new( (int)zone.U32( at.At( 0 ) ), (int)zone.U32( at.At( 4 ) ), (int)(zone.F32( at.At( 8 ) ) is > 0 and var pieces ? 1 / pieces : 0), Enumerable.Range( 0, ends ).Select( Corner ).ToArray() );
	}

	static float[] Vector( Zone zone, ZonePtr at ) => [zone.F32( at ), zone.F32( at.At( 4 ) ), zone.F32( at.At( 8 ) )];
	static EffectMotion ReadMotion( Zone zone, ZonePtr at ) => new( Vector( zone, at ), Vector( zone, at.At( 12 ) ), Vector( zone, at.At( 24 ) ), Vector( zone, at.At( 36 ) ) );
	static EffectMotion[] ReadMotion( Zone zone, ZonePtr at, int count ) => Enumerable.Range( 0, count ).Select( i => ReadMotion( zone, at.At( i * MotionSize ) ) ).ToArray();
	/// <remarks>Colours are stored blue first.</remarks>
	static EffectLook ReadLook( Zone zone, ZonePtr at ) => new( new[] { 2, 1, 0, 3 }.Select( i => zone.U8( at.At( i ) ) / 255f ).ToArray(),
		zone.F32( at.At( 4 ) ), zone.F32( at.At( 8 ) ), zone.F32( at.At( 12 ) ), zone.F32( at.At( 16 ) ), zone.F32( at.At( 20 ) ) );
}

/// <summary>A corner of what a trail looks like from the front, and where that is across its picture.</summary>
public readonly record struct TrailPart( float X, float Y, float Across );

/// <param name="Scroll">In how many milliseconds its picture passes by once.</param>
/// <param name="Repeat">After how many units its picture starts again.</param>
/// <param name="Split">How far apart its pieces are.</param>
/// <param name="Parts">Every two make a flat piece.</param>
public sealed record EffectTrail( int Scroll, int Repeat, int Split, TrailPart[] Parts );
