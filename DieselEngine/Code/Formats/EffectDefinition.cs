using System.Globalization;
using System.Text;

namespace Diesel;

/// <summary>Original Diesel particle stacks. Unknown operators stay in the source and are reported.</summary>
sealed class EffectDefinition
{
	public XmlNode Root { get; }
	public XmlNode[] Atoms { get; }
	public string[] Textures { get; }
	public string[] Unsupported { get; }
	public string[] ChildEffects { get; }
	public XmlNode[] Models => Atoms.SelectMany( a => a.Element( "visualizerstack" )?.Elements( "model" ) ?? [] ).ToArray();
	public bool IsLooping => Atoms.Any( a => Number( a, "lifetime", 1 ) < 0 );
	public bool HasPlayback => ChildEffects.Length > 0 || Atoms.Any( a => a.Element( "visualizerstack" )?.Children.Any( v => v.Name is "billboard" or "light" or "trail" or "model" ) == true );
	public string Source { get; }
	public float EndTime { get; }
	// Compiled on first use: indexing only needs HasPlayback, not compiled particle plans.
	(Dictionary<XmlNode, EffectParticlePlan> Plans, Dictionary<XmlNode, string> Fallbacks)? compiled;
	public IReadOnlyDictionary<XmlNode, EffectParticlePlan> ParticlePlans => Compiled().Plans;
	public IReadOnlyDictionary<XmlNode, string> ParticleFallbacks => Compiled().Fallbacks;
	(Dictionary<XmlNode, EffectParticlePlan> Plans, Dictionary<XmlNode, string> Fallbacks) Compiled()
	{
		if ( compiled is { } value ) return value;
		var plans = new Dictionary<XmlNode, EffectParticlePlan>();
		var fallbacks = new Dictionary<XmlNode, string>();
		foreach ( var atom in Atoms )
		{
			if ( EffectParticlePlan.Compile( atom, out var reason ) is { } plan ) plans.Add( atom, plan );
			else fallbacks.Add( atom, reason );
		}
		compiled = (plans, fallbacks);
		return (plans, fallbacks);
	}
	public EffectDefinition( byte[] bytes )
	{
		Source = Encoding.UTF8.GetString( bytes );
		Root = XmlNode.Parse( Source );
		if ( Root.Name != "effect" ) throw new InvalidDataException( "Expected a Diesel effect." );
		Atoms = Root.Elements( "atom" ).ToArray();
		if ( Atoms.Length > 256 ) throw new InvalidDataException( "Too many effect atoms." );
		EndTime = Atoms.Select( a => Number( a, "lifetime", 1 ) < 0 ? float.PositiveInfinity
			: Number( a, "start_time" ) + Number( a, "lifetime", 1 ) ).DefaultIfEmpty().Max();
		Textures = Atoms.SelectMany( a => a.Element( "visualizerstack" )?.Children ?? [] )
			.Select( n => n.Attribute( "texture" ) ).Where( n => !string.IsNullOrEmpty( n ) ).Distinct().ToArray();
		ChildEffects = Atoms.SelectMany( a => a.Elements( "effect_spawn" ) ).Select( s => s.Attribute( "effect" ) )
			.Where( p => !string.IsNullOrEmpty( p ) ).Distinct().ToArray();
		Unsupported = Atoms.SelectMany( a => a.Children.Where( n => n.Name.EndsWith( "stack" ) )
			.SelectMany( n => n.Children ) ).Where( n => !Supported.Contains( n.Name ) )
			.Select( n => n.Name ).Distinct().Order().ToArray();
	}
	static readonly HashSet<string> Supported = [
		"boxrandomposition", "localboxrandomposition", "boxrandomvelocity", "boxrandomaspectsize",
		"boxrandomsize", "boxrandomangle", "boxrandomanglevelocity", "boxrandomage", "constantage",
		"boxrandomuvoffset", "constantacceleration", "velocityintegrator", "scaledvelocityintegrator",
		"anglevelocityintegrator", "ager", "worldtransform", "billboard", "teleporter", "eventtick",
		"boxrandomopacity", "boxrandomcolor", "boxrandomcolorgradient",
		"light", "trail", "model", "planecollision", "particleworldcollision", "centervelocity", "boxrandomrotation", "rotationbyvelocity"
	];
	// Vectors and curves are memoized per node: the compatibility particle path evaluates them per particle per frame.
	public static float Number( XmlNode n, string key, float fallback = 0 )
	{
		if ( n?.Attribute( key ) is not { } text ) return fallback;
		return float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value ) && float.IsFinite( value )
			? value : throw new InvalidDataException( $"Invalid effect number {key}={text}." );
	}
	public static Vector3 Vector( XmlNode n, string key, Vector3 fallback = default )
	{
		if ( n?.Attribute( key ) is null ) return fallback;
		return n.Decoded( "vector", key, ParseVector );
	}
	static Vector3 ParseVector( XmlNode n, string key )
	{
		string text = n.Attribute( key );
		var parts = text.Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		if ( parts.Length is < 1 or > 3 ) throw new InvalidDataException( $"Invalid effect vector {text}." );
		var values = parts.Select( p => float.Parse( p, CultureInfo.InvariantCulture ) ).ToArray();
		if ( values.Any( v => !float.IsFinite( v ) ) ) throw new InvalidDataException( "Nonfinite effect vector." );
		return new Vector3( values[0], values.Length > 1 ? values[1] : values[0], values.Length > 2 ? values[2] : values[0] );
	}

	sealed record CurveKeys( float[] Times, Vector3[] Values, bool Loop );
	static CurveKeys ReadCurve( XmlNode node, string name )
	{
		var curve = node.Element( name );
		var keys = curve?.Elements( "key" ).ToArray() ?? [];
		if ( keys.Length == 0 ) return null;
		return new( keys.Select( k => Number( k, "t" ) ).ToArray(), keys.Select( k => Vector( k, "v" ) ).ToArray(),
			curve.Attribute( "loop" ) == "true" );
	}
	public static Vector3 Curve( XmlNode node, string name, float time, Vector3 fallback )
	{
		if ( node?.Decoded( "curve", name, ReadCurve ) is not { } curve ) return fallback;
		var times = curve.Times;
		float end = times[^1];
		if ( curve.Loop && end > 0 ) time %= end;
		for ( int i = 1; i < times.Length; i++ )
		{
			if ( times[i] > time )
			{
				float start = times[i - 1];
				return Vector3.Lerp( curve.Values[i - 1], curve.Values[i],
					Math.Clamp( (time - start) / Math.Max( .00001f, times[i] - start ), 0, 1 ) );
			}
		}
		return curve.Values[^1];
	}
}
