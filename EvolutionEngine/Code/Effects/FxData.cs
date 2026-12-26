using System;
using System.Globalization;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>What an effect is made of.</summary>
internal enum FxKind
{
	/// <summary>Something this mount can't show.</summary>
	Unknown,
	/// <summary>Creates other effects.</summary>
	Spawner,
	Particles,
	GpuParticles,
	/// <summary>Particles that land on what is near.</summary>
	ParticleCaster,
	/// <summary>A mesh whose material changes over its life.</summary>
	Decoration,
	LensFlare,
	Light,
	/// <summary>Is left behind by something that moves.</summary>
	Trail,
	/// <summary>Goes from one point to another.</summary>
	Beam,
	Projectile,
	/// <summary>Picks an effect for the material that is hit.</summary>
	Hit,
	Decal,
	/// <summary>Covers the whole character that it is on.</summary>
	Body
}

/// <summary>An effect's properties. Those it sets itself come before those it inherits.</summary>
internal sealed class FxData
{
	readonly (string Folder, PropertyNode Properties)[] _lineage;

	public string Path { get; }
	/// <summary>The last part of the path.</summary>
	public string Name { get; }
	public FxKind Kind { get; }

	public FxData( PackagesBin packages, string path )
	{
		Path = path;
		Name = path[(path.LastIndexOf( '/' ) + 1)..];
		var lineage = packages.Lineage( path );
		_lineage = lineage.Select( x => (PackagesBin.FolderOf( x ), PropertyNode.Parse( packages.ReadText( x ) )) ).ToArray();
		Kind = lineage.Select( KindOf ).FirstOrDefault( x => x != FxKind.Unknown );
	}

	static FxKind KindOf( string type ) => type switch
	{
		"/EE/Types/Effects/Spawner" => FxKind.Spawner,
		"/EE/Types/Effects/ParticleSys" => FxKind.Particles,
		"/EE/Types/Effects/GPUParticleSys" => FxKind.GpuParticles,
		"/EE/Types/Effects/ParticleCaster" => FxKind.ParticleCaster,
		"/EE/Types/Engine/Decoration" or "/Lotus/Types/Game/LotusEffectDecoration" => FxKind.Decoration,
		"/EE/Types/Effects/LensFlare" => FxKind.LensFlare,
		"/EE/Types/Engine/Light" => FxKind.Light,
		"/Lotus/Types/Game/LotusWeaponTrail" => FxKind.Trail,
		"/Lotus/Types/Game/LotusBeam" => FxKind.Beam,
		"/EE/Types/Engine/Projectile" or "/Lotus/Types/Weapon/BoltoProjectile" or "/Lotus/Types/Weapon/WaveProjectile" => FxKind.Projectile,
		"/EE/Types/Engine/HitEffect" => FxKind.Hit,
		"/Lotus/Types/Game/LotusDynamicDecalProjector" or "/EE/Types/Engine/DeferredDecalProjector" => FxKind.Decal,
		"/Lotus/Types/Game/LotusDynamicProjector" => FxKind.Body,
		_ => FxKind.Unknown
	};

	/// <summary>The property nearest to the effect itself, or null.</summary>
	public PropertyNode this[string key] => _lineage.Select( x => x.Properties[key] ).FirstOrDefault( x => x is not null );

	public string Text( string key ) => this[key]?.Value is { } value && PropertyNode.IsSet( value ) ? value : null;
	public float Number( string key, float normal = 0 ) => this[key]?.Number ?? normal;
	public bool Is( string key, bool normal = false ) => this[key]?.Number is { } value ? value != 0 : normal;
	/// <summary>A single number is a range from and to itself.</summary>
	public (float Min, float Max) Range( string key, float min = 0, float max = 0 ) => this[key] is not { } node ? (min, max) : node.Range ?? (node.Number is { } number ? (number, number) : (min, max));
	public float[] Numbers( string key ) => NumbersOf( this[key] );
	/// <summary>A path as an absolute one, or null.</summary>
	public string Link( string key )
	{
		foreach ( var (folder, properties) in _lineage )
			if ( properties[key] is { } node ) return PropertyNode.IsSet( node.Value ) ? PackagesBin.ResolvePath( folder, node.Value ) : null;
		return null;
	}

	/// <summary>The elements of the nearest list that has this name, with the folder that their paths are relative to.</summary>
	public (string Folder, IReadOnlyList<PropertyNode> Items) List( string key )
	{
		foreach ( var (folder, properties) in _lineage )
			if ( properties[key] is { } node ) return (folder, node.Children);
		return ("/", []);
	}

	/// <summary>Null when there is none, or it has no points.</summary>
	public FxCurve Curve( string key ) => FxCurve.Read( this[key] );

	/// <summary>What the effect changes about its material, by the name of the property. The nearest value counts.</summary>
	public Dictionary<string, float[]> MaterialParams()
	{
		var found = new Dictionary<string, float[]>();
		foreach ( var (_, properties) in _lineage )
			foreach ( var node in properties["MaterialParams"]?.Children ?? [] )
				if ( node["name"]?.Value is { } name && NumbersOf( node["value"] ) is { Length: > 0 } value ) found.TryAdd( name, value );
		return found;
	}

	/// <summary>Reads 1 or {1,2,3}. Empty when it is something else.</summary>
	public static float[] NumbersOf( PropertyNode node )
	{
		if ( node?.Value is null ) return [];
		var parts = node.Value.Trim( '{', '}' ).Split( ',' );
		var numbers = new float[parts.Length];
		for ( int i = 0; i < parts.Length; i++ )
			if ( !float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i] ) ) return [];
		return numbers;
	}

	/// <summary>Colours such as {209,101,42,255}, which are as they look on screen. Null when there is none, which needs its type here because a colour can also be made from a text.</summary>
	public static Color? ColorOf( float[] bytes ) => bytes.Length < 3 ? default( Color? ) : new Color( bytes[0] / 255, bytes[1] / 255, bytes[2] / 255, bytes.Length > 3 ? bytes[3] / 255 : 1 );
}

/// <summary>A value that changes over the life of an effect.</summary>
/// <param name="smooth">Whether it goes through the points without corners.</param>
internal sealed class FxCurve( (float Time, float Value)[] points, bool smooth = false )
{
	/// <summary>How many straight pieces are as good as a smooth one, for the curves of the engine.</summary>
	const int PiecesPerPoint = 6;

	public IReadOnlyList<(float Time, float Value)> Points => points;

	public static FxCurve Read( PropertyNode node )
	{
		var points = node?["Values"]?.Children.Where( x => x["Time"]?.Number is not null && x["Value"]?.Number is not null ).Select( x => (x["Time"].Number.Value, x["Value"].Number.Value) ).OrderBy( x => x.Item1 ).ToArray();
		return points is { Length: > 0 } ? new( points, node["SplineType"]?.Value == "CUBIC_SPLINE" ) : null;
	}

	public float At( float time )
	{
		int next = 0;
		while ( next < points.Length && points[next].Time < time ) next++;
		if ( next == points.Length ) return points[^1].Value;
		if ( next == 0 ) return points[0].Value;
		var (from, to) = (points[next - 1], points[next]);
		float span = to.Time - from.Time, part = (time - from.Time) / span;
		if ( !smooth ) return MathX.Lerp( from.Value, to.Value, part );
		float square = part * part, cube = square * part;
		return from.Value * (2 * cube - 3 * square + 1) + to.Value * (3 * square - 2 * cube)
			+ (Slope( next - 1 ) * (cube - 2 * square + part) + Slope( next ) * (cube - square)) * span;
	}

	float Slope( int point )
	{
		var (before, after) = (points[Math.Max( point - 1, 0 )], points[Math.Min( point + 1, points.Length - 1 )]);
		return after.Time > before.Time ? (after.Value - before.Value) / (after.Time - before.Time) : 0;
	}

	public Curve ToCurve( float scale = 1 )
	{
		var frames = new List<Curve.Frame>();
		for ( int i = 0; i < points.Length; i++ )
		{
			for ( int piece = 1; smooth && i > 0 && piece < PiecesPerPoint; piece++ )
			{
				float time = MathX.Lerp( points[i - 1].Time, points[i].Time, (float)piece / PiecesPerPoint );
				Add( time, At( time ) );
			}
			Add( points[i].Time, points[i].Value );
		}
		return new( frames.ToArray() );

		void Add( float time, float value ) => frames.Add( new Curve.Frame( time, value * scale ) { Mode = Curve.HandleMode.Linear } );
	}
}
