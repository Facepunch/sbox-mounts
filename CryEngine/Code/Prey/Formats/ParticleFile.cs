using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Prey.Formats;

using Vector3 = System.Numerics.Vector3;

/// <summary>A number that may differ from one particle to the next, and over the life of a particle or of what they come from.</summary>
internal sealed class Changing
{
	const int Steps = 32;
	public readonly float Base, Random;
	readonly float[] age, strength;

	public static readonly Changing Zero = new( 0 ), One = new( 1 );

	public Changing( float value ) => Base = value;

	Changing( string text, float missing )
	{
		var parts = ParticleText.Split( text, ',' );
		Base = parts.Length > 0 && ParticleText.Number( parts[0], out float value ) ? value : missing;
		foreach ( var part in parts )
		{
			if ( ParticleText.Named( part, "Random" ) is { } random )
				ParticleText.Number( random, out Random );
			else if ( ParticleText.Named( part, "ParticleAge" ) is { } over )
				age = ParticleText.Curve( over, Steps );
			else if ( ParticleText.Named( part, "EmitterStrength" ) is { } through )
				strength = ParticleText.Curve( through, Steps );
		}
	}

	/// <param name="otherwise">What it is when nothing's said, or only how it changes: the game leaves out what's as usual.</param>
	public static Changing Read( string text, float otherwise ) => string.IsNullOrEmpty( text ) ? new Changing( otherwise ) : new Changing( text, otherwise );

	/// <summary>Whether it's never anything but nothing.</summary>
	public bool Nothing => Base == 0;
	public bool Ages => age is not null;

	/// <param name="chance">This particle's own, from 0 to 1.</param>
	/// <param name="through">How far through its life what it comes from was.</param>
	public float Start( float chance, float through ) => Base * (1 - Random * chance) * At( strength, through );

	/// <summary>How much of that there is at some age, from 0 to 1.</summary>
	public float Over( float old ) => At( age, old );

	internal static float At( float[] curve, float where )
	{
		if ( curve is null )
			return 1;
		float at = Math.Clamp( where, 0, 1 ) * Steps;
		int i = Math.Min( (int)at, Steps - 1 );
		return curve[i] + (curve[i + 1] - curve[i]) * (at - i);
	}
}

/// <summary>The way that particles' settings are written: values between commas, and curves as keys between semicolons.</summary>
internal static class ParticleText
{
	/// <summary>Only where it isn't inside brackets.</summary>
	public static string[] Split( string text, char by )
	{
		if ( string.IsNullOrEmpty( text ) )
			return Array.Empty<string>();
		var result = new List<string>();
		int deep = 0, from = 0;
		for ( int i = 0; i < text.Length; i++ )
		{
			if ( text[i] == '(' )
				deep++;
			else if ( text[i] == ')' )
				deep--;
			else if ( text[i] == by && deep == 0 )
			{
				result.Add( text.Substring( from, i - from ) );
				from = i + 1;
			}
		}
		result.Add( text.Substring( from ) );
		return result.ToArray();
	}

	public static bool Number( string text, out float value ) => float.TryParse( Bare( text ), NumberStyles.Float, CultureInfo.InvariantCulture, out value );

	/// <summary>What follows a name and an equals sign, or null when it isn't that.</summary>
	public static string Named( string part, string name )
		=> part.Length > name.Length && part[name.Length] == '=' && part.StartsWith( name, StringComparison.OrdinalIgnoreCase ) ? part.Substring( name.Length + 1 ) : null;

	public static string Of( string text, string name ) => Split( text, ',' ).Select( x => Named( x, name ) ).FirstOrDefault( x => x is not null );

	public static string Bare( string text ) => text is { Length: > 1 } && text[0] == '(' && text[^1] == ')' ? text.Substring( 1, text.Length - 2 ) : text;

	public static Vector3 Three( string text, float missing = 0 )
	{
		float One( string name ) => Of( Bare( text ), name ) is { } found && Number( found, out float value ) ? value : missing;
		return new Vector3( One( "x" ), One( "y" ), One( "z" ) );
	}

	/// <summary>Where the keys are, and how steep it is there: a key may say that it's flat to either side of it.</summary>
	static (float At, string Value, bool FlatIn, bool FlatOut)[] Keys( string text ) => Split( Bare( text ), ';' ).Select( key =>
	{
		float at = 0, flags = 0;
		if ( Of( key, "t" ) is { } t )
			Number( t, out at );
		if ( Of( key, "flags" ) is { } f )
			Number( f, out flags );
		return (at, Of( key, "v" ), ((int)flags >> 2 & 7) != 0, ((int)flags >> 5 & 7) != 0);
	} ).ToArray();

	public static float[] Curve( string text, int steps )
	{
		var keys = Keys( text );
		return Smooth( keys, keys.Select( x => x.Value is not null && Number( x.Value, out float value ) ? value : 0 ).ToArray(), steps );
	}

	/// <summary>The same for a colour.</summary>
	public static Vector3[] Colors( string text, int steps )
	{
		var keys = Keys( text );
		var values = keys.Select( x => x.Value is null ? Vector3.Zero : Three( x.Value ) ).ToArray();
		var (r, g, b) = (Smooth( keys, values.Select( x => x.X ).ToArray(), steps ), Smooth( keys, values.Select( x => x.Y ).ToArray(), steps ), Smooth( keys, values.Select( x => x.Z ).ToArray(), steps ));
		return r.Select( ( x, i ) => new Vector3( x, g[i], b[i] ) ).ToArray();
	}

	static float[] Smooth( (float At, string Value, bool FlatIn, bool FlatOut)[] keys, float[] values, int steps )
	{
		var result = new float[steps + 1];
		if ( keys.Length == 0 )
			return result;

		// How steep it is at each, going by those beside it, and level at a peak
		float Slope( int from ) => from < 0 || from + 1 >= keys.Length || keys[from + 1].At <= keys[from].At ? 0 : (values[from + 1] - values[from]) / (keys[from + 1].At - keys[from].At);
		float Steep( int key )
		{
			float before = Slope( key - 1 ), after = Slope( key );
			if ( key == 0 )
				return after;
			if ( key == keys.Length - 1 )
				return before;
			return before * after <= 0 ? 0 : 2 * before * after / (before + after);
		}

		int now = 0;
		for ( int i = 0; i <= steps; i++ )
		{
			float at = (float)i / steps;
			while ( now + 1 < keys.Length && keys[now + 1].At <= at )
				now++;
			if ( at <= keys[0].At )
				result[i] = values[0];
			else if ( now + 1 >= keys.Length )
				result[i] = values[^1];
			else
			{
				float wide = keys[now + 1].At - keys[now].At, x = (at - keys[now].At) / wide, xx = x * x, xxx = xx * x;
				float leaves = keys[now].FlatOut ? 0 : Steep( now ), comes = keys[now + 1].FlatIn ? 0 : Steep( now + 1 );
				result[i] = (2 * xxx - 3 * xx + 1) * values[now] + (xxx - 2 * xx + x) * wide * leaves + (-2 * xxx + 3 * xx) * values[now + 1] + (xxx - xx) * wide * comes;
			}
		}
		return result;
	}
}

internal enum ParticleFacing { Camera, Upright, Free, Velocity, Surface }
internal enum ParticleFrom { Emitter, Start, Death, Hit }

/// <summary>One kind of particle of an effect, as the game has it: how many, for how long, what they look like and how they move. In the game's own space.</summary>
internal sealed class ParticleLayer
{
	public string Name { get; private init; }
	public List<ParticleLayer> Children { get; } = new();

	public ParticleFrom From { get; private init; }
	public Changing Count { get; private init; }
	public bool Continuous { get; private init; }
	public Changing Delay { get; private init; }

	/// <summary>How long they keep coming, or 0 for ever.</summary>
	public Changing Lasts { get; private init; }

	/// <summary>How long until it starts over, or 0 for never.</summary>
	public Changing Again { get; private init; }
	public Changing Life { get; private init; }

	/// <summary>How many more there are when what they come from moves.</summary>
	public float Dense { get; private init; }

	public Vector3 Offset { get; private init; }
	public Vector3 Spread { get; private init; }
	public float Round { get; private init; }
	public float Hollow { get; private init; }

	public Changing FocusAngle { get; private init; }
	public Changing FocusTurn { get; private init; }
	public bool FocusCamera { get; private init; }
	public bool FocusDown { get; private init; }
	public bool Outward { get; private init; }
	public Changing Angle { get; private init; }
	public Changing Speed { get; private init; }
	public float Inherits { get; private init; }
	public Changing Drag { get; private init; }
	public Changing Gravity { get; private init; }
	public Vector3 Push { get; private init; }
	public Changing Wander { get; private init; }
	public Changing Swirl { get; private init; }
	public Changing SwirlSpeed { get; private init; }
	public bool Drawn { get; private init; }
	public bool Moves { get; private init; }
	public bool Follows { get; private init; }
	public bool FollowsTurn { get; private init; }
	public bool Collides { get; private init; }
	public bool Stops { get; private init; }
	public float Bounce { get; private init; }

	public ParticleFacing Facing { get; private init; }
	public bool AlongVelocity { get; private init; }
	public Vector3 FirstAngles { get; private init; }
	public Vector3 AnyAngles { get; private init; }
	public Vector3 Spin { get; private init; }
	public Vector3 AnySpin { get; private init; }

	public Changing Size { get; private init; }
	public Changing Aspect { get; private init; }
	public Changing Wide { get; private init; }
	public Changing High { get; private init; }

	/// <summary>Only for those that aren't flat.</summary>
	public Changing Deep { get; private init; }
	public Changing Stretch { get; private init; }
	public Changing PivotX { get; private init; }
	public Changing PivotY { get; private init; }
	public Changing Tail { get; private init; }

	/// <summary>They're the corners of a ribbon.</summary>
	public bool Ribbon { get; private init; }
	public bool RibbonToOrigin { get; private init; }
	public bool RibbonStretched { get; private init; }
	public float RibbonRepeats { get; private init; }

	public string Texture { get; private init; }
	public string Material { get; private init; }
	public string Model { get; private init; }
	public bool Additive { get; private init; }
	public int TilesX { get; private init; }
	public int TilesY { get; private init; }
	public int FirstTile { get; private init; }
	public int Variants { get; private init; }
	public int Frames { get; private init; }

	/// <summary>Pictures in a second, or 0 to show them all over a particle's life.</summary>
	public float Rate { get; private init; }
	public bool Loops { get; private init; }
	public bool Blends { get; private init; }
	public float Flips { get; private init; }
	readonly float[] film;

	public Changing Alpha { get; private init; }
	readonly float[] clip;
	public Vector3 Color { get; private init; }
	public float AnyColor { get; private init; }
	public bool AnyHue { get; private init; }
	readonly Vector3[] colors;
	public float Lit { get; private init; }
	public float Glows { get; private init; }
	public float Nearer { get; private init; }
	public bool Soft { get; private init; }
	public float Seen { get; private init; }
	public float SeenFrom { get; private init; }

	/// <summary>It gives light, and isn't seen itself.</summary>
	public bool Light { get; private init; }
	public Changing LightRadius { get; private init; }
	public Changing LightStrength { get; private init; }

	/// <summary>Its colour at some age.</summary>
	public Vector3 ColorOver( float age )
	{
		if ( colors is null )
			return Vector3.One;
		float at = Math.Clamp( age, 0, 1 ) * (colors.Length - 1);
		int i = Math.Min( (int)at, colors.Length - 2 );
		return Vector3.Lerp( colors[i], colors[i + 1], at - i );
	}

	/// <summary>Which of its pictures it's at, by how far along it is.</summary>
	public float FilmOver( float along ) => film is null ? along : Changing.At( film, along );

	/// <summary>What of its picture is left at how clear it is: from how dark on, over how much of it, and how strong.</summary>
	public (float From, float Over, float Strength) ClipAt( float alpha )
	{
		if ( clip is null )
			return (0, 1, alpha);
		float a = Math.Clamp( alpha, 0, 1 );
		float Between( int i ) => clip[i] + (clip[i + 1] - clip[i]) * a;
		return (Between( 2 ), Between( 4 ), Between( 0 ));
	}

	/// <summary>Null for one that's off, with nothing in it that isn't.</summary>
	/// <param name="above">What it's inside of, which some go by.</param>
	public static ParticleLayer Read( CryXml node, Dictionary<string, string> above = null )
	{
		var set = node.Child( "Params" )?.Attributes ?? new();
		if ( above is not null && set.GetValueOrDefault( "Inheritance" ) == "Parent" )
		{
			var all = new Dictionary<string, string>( above, StringComparer.OrdinalIgnoreCase );
			foreach ( var (name, value) in set )
				all[name] = value;
			set = all;
		}
		string Get( string name ) => set.GetValueOrDefault( name );
		bool Is( string name ) => Get( name ) is { } x && (x == "1" || x.StartsWith( "true", StringComparison.OrdinalIgnoreCase ));
		float Plain( string name, float otherwise ) => Get( name ) is { } x && ParticleText.Number( ParticleText.Split( x, ',' )[0], out float value ) ? value : otherwise;

		// What's off itself may still hold others together
		bool off = Get( "Enabled" ) is "false" or "0";

		var tiles = Get( "TextureTiling" );
		float Tile( string name, float otherwise ) => ParticleText.Of( tiles, name ) is { } x && ParticleText.Number( x, out float value ) ? value : otherwise;
		var sides = Get( "NonUniformScale" );
		var ribbon = Get( "Connection" );
		var light = Get( "LightSource" );
		var color = ParticleText.Split( Get( "Color" ), ',' );
		var anyColor = ParticleText.Bare( color.Select( x => ParticleText.Named( x, "Random" ) ).FirstOrDefault( x => x is not null ) );
		float random = 0;
		if ( anyColor is not null )
			ParticleText.Number( ParticleText.Split( anyColor, ',' )[0], out random );
		var follows = Get( "MoveRelativeEmitter" ) ?? "";
		var target = Get( "TargetAttraction" ) ?? "";

		var layer = new ParticleLayer( ReadClip( Get( "AlphaClip" ) ), color.Select( x => ParticleText.Named( x, "ParticleAge" ) ).FirstOrDefault( x => x is not null ) is { } over ? ParticleText.Colors( over, 32 ) : null,
			ParticleText.Of( tiles, "AnimCurve" ) is { } curve ? ParticleText.Curve( curve, 32 ) : null )
		{
			Name = node["Name"] ?? "",
			From = Get( "SpawnIndirection" ) switch { "ParentStart" => ParticleFrom.Start, "ParentDeath" => ParticleFrom.Death, "ParentCollide" => ParticleFrom.Hit, _ => ParticleFrom.Emitter },
			Count = Changing.Read( off ? null : Get( "Count" ), 0 ),
			Continuous = Is( "Continuous" ),
			Delay = Changing.Read( Get( "SpawnDelay" ), 0 ),
			Lasts = Changing.Read( Get( "EmitterLifeTime" ), 0 ),
			Again = Changing.Read( Get( "PulsePeriod" ), 0 ),
			Life = Changing.Read( Get( "ParticleLifeTime" ), 0 ),
			Dense = Plain( "MaintainDensity", 0 ),
			Offset = ParticleText.Three( Get( "PositionOffset" ) ),
			Spread = ParticleText.Three( Get( "RandomOffset" ) ),
			Round = Plain( "OffsetRoundness", 0 ),
			Hollow = Plain( "OffsetInnerFraction", 0 ),
			FocusAngle = Changing.Read( Get( "FocusAngle" ), 0 ),
			FocusTurn = Changing.Read( Get( "FocusAzimuth" ), 0 ),
			FocusCamera = Plain( "FocusCameraDir", 0 ) > 0.5f,
			FocusDown = Is( "FocusGravityDir" ),
			Outward = Is( "EmitOffsetDir" ),
			Angle = Changing.Read( Get( "EmitAngle" ), 0 ),
			Speed = Changing.Read( Get( "Speed" ), 0 ),
			Inherits = Plain( "InheritVelocity", 0 ),
			Drag = Changing.Read( Get( "AirResistance" ), 0 ),
			Gravity = Changing.Read( Get( "GravityScale" ), 0 ),
			Push = ParticleText.Three( Get( "Acceleration" ) ),
			Wander = Changing.Read( Get( "Turbulence3DSpeed" ), 0 ),
			Swirl = Changing.Read( Get( "TurbulenceSize" ), 0 ),
			SwirlSpeed = Changing.Read( Get( "TurbulenceSpeed" ), 0 ),
			Drawn = target.Contains( "OwnEmitter" ),
			Moves = !Is( "NoOffset" ),
			Follows = follows.StartsWith( "true" ),
			FollowsTurn = !follows.Contains( "IgnoreRotation=true" ),
			Collides = Get( "PhysicsType" ) is "SimpleCollision" or "RigidBody" || Is( "CollideTerrain" ) || Is( "CollideStaticObjects" ),
			Stops = Get( "FinalCollision" ) is "Stop" or "Die" || Get( "MaxCollisionEvents" ) == "1",
			Bounce = Plain( "Elasticity", 0 ),
			Facing = Get( "Facing" ) switch { "CameraX" => ParticleFacing.Upright, "Free" => ParticleFacing.Free, "Velocity" => ParticleFacing.Velocity, "Horizontal" or "Decal" or "Terrain" => ParticleFacing.Surface, _ => ParticleFacing.Camera },
			AlongVelocity = Is( "OrientToVelocity" ),
			FirstAngles = ParticleText.Three( Get( "InitAngles" ) ),
			AnyAngles = ParticleText.Three( Get( "RandomAngles" ) ),
			Spin = ParticleText.Three( Get( "RotationRate" ) ),
			AnySpin = ParticleText.Three( Get( "RandomRotationRate" ) ),
			Size = Changing.Read( Get( "Size" ), 1 ),
			Aspect = Changing.Read( Get( "Aspect" ), 1 ),
			Wide = Side( sides, "XAxisScale" ),
			High = Side( sides, "YAxisScale" ),
			Deep = Side( sides, "ZAxisScale" ),
			Stretch = Changing.Read( Get( "Stretch" ), 0 ),
			PivotX = Changing.Read( Get( "PivotX" ), 0 ),
			PivotY = Changing.Read( Get( "PivotY" ), 0 ),
			Tail = Changing.Read( Get( "TailLength" ), 0 ),
			Ribbon = ribbon is not null && ribbon.StartsWith( "true" ),
			RibbonToOrigin = ribbon?.Contains( "ConnectToOrigin=true" ) ?? false,
			RibbonStretched = ribbon?.Contains( "PerStream" ) ?? false,
			RibbonRepeats = ParticleText.Of( ribbon, "TextureFrequency" ) is { } often && ParticleText.Number( often, out float repeats ) ? repeats : 1,
			Texture = Get( "Texture" ),
			Material = Get( "Material" ),
			Model = Get( "Geometry" ),
			Additive = Get( "BlendType" ) == "Additive",
			TilesX = Math.Max( (int)Tile( "TilesX", 1 ), 1 ),
			TilesY = Math.Max( (int)Tile( "TilesY", 1 ), 1 ),
			FirstTile = (int)Tile( "FirstTile", 0 ),
			Variants = Math.Max( (int)Tile( "VariantCount", 1 ), 1 ),
			Frames = Math.Max( (int)Tile( "AnimFramesCount", 1 ), 1 ),
			Rate = Tile( "AnimFramerate", 0 ),
			Loops = tiles?.Contains( "AnimCycle=Loop" ) ?? false,
			Blends = tiles?.Contains( "AnimBlend=true" ) ?? false,
			Flips = Tile( "FlipChance", 0 ),
			// Without the usual to go by, what isn't said is nothing
			Alpha = Changing.Read( Get( "Alpha" ), Get( "Inheritance" ) == "Zero" ? 0 : 1 ),
			Color = color.Length > 0 && color[0].StartsWith( '(' ) ? ParticleText.Three( color[0] ) : Vector3.One,
			AnyColor = random,
			AnyHue = anyColor?.Contains( "RandomHue=true" ) ?? false,
			Lit = Plain( "DiffuseLighting", 1 ),
			Glows = Plain( "EmissiveLighting", 0 ),
			Nearer = -Plain( "CameraDistanceOffset", 0 ),
			Soft = Is( "SoftParticle" ),
			Seen = Plain( "CameraMaxDistance", 0 ),
			SeenFrom = Plain( "CameraMinDistance", 0 ),
			Light = light is not null && (light.Contains( "Radius" ) || light.Contains( "Intensity" )),
			LightRadius = Changing.Read( ParticleText.Bare( ParticleText.Of( light, "Radius" ) ), 0 ),
			LightStrength = Changing.Read( ParticleText.Bare( ParticleText.Of( light, "Intensity" ) ), 1 ),
		};

		foreach ( var inner in node.Child( "Childs" )?.Children ?? new() )
		{
			if ( Read( inner, set ) is { } child && (!off || child.From == ParticleFrom.Emitter) )
				layer.Children.Add( child );
		}
		return off && layer.Children.Count == 0 ? null : layer;
	}

	ParticleLayer( float[] clip, Vector3[] colors, float[] film ) => (this.clip, this.colors, this.film) = (clip, colors, film);

	static Changing Side( string sides, string name ) => ParticleText.Of( sides, name ) is { } found ? Changing.Read( ParticleText.Bare( found ), 1 ) : Changing.One;

	static float[] ReadClip( string text )
	{
		if ( string.IsNullOrEmpty( text ) )
			return null;
		var result = new float[] { 0, 1, 0, 0, 1, 1 };
		string[] names = { "Scale", "SourceMin", "SourceWidth" };
		for ( int i = 0; i < names.Length; i++ )
		{
			var inside = ParticleText.Bare( ParticleText.Of( text, names[i] ) );
			if ( ParticleText.Of( inside, "Min" ) is { } low )
				ParticleText.Number( low, out result[i * 2] );
			if ( ParticleText.Of( inside, "Max" ) is { } high )
				ParticleText.Number( high, out result[i * 2 + 1] );
		}
		return result;
	}

	/// <summary>This one, and all that come with it.</summary>
	public IEnumerable<ParticleLayer> Everything => Children.SelectMany( x => x.Everything ).Prepend( this );
}

/// <summary>The game's effects by their full names, and what a creature wears of them. Safe to use from any thread once read.</summary>
internal sealed class ParticleFile
{
	/// <summary>Where on a creature an effect goes, in metres and degrees from there.</summary>
	public readonly record struct Worn( string Place, string Effect, Vector3 Offset, Vector3 Turn );

	readonly Dictionary<string, CryXml> nodes = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, ParticleLayer> made = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, Worn[]> sets = new( StringComparer.OrdinalIgnoreCase );

	public ParticleFile( Func<string, byte[]> read )
	{
		foreach ( var library in new[] { "Characters", "Player", "PlayerWeapons", "LevelShared" } )
		{
			if ( read( $"Libs/Particles/{library}.xml" ) is not { } data )
				continue;
			foreach ( var node in CryXml.Read( data ).Children )
			{
				// Of what's in the levels only how a Mimic becomes several
				if ( node["Name"] is { } name && (library != "LevelShared" || name.StartsWith( "Cinematic.SimLabs.Decontamination" )) )
					nodes[$"{library}.{name}"] = node;
			}
		}

		if ( read( "Ark/VisualEffects/CharacterAttachmentEffects.xml" ) is { } worn )
			Gather( CryXml.Read( worn ) );
	}

	void Gather( CryXml node )
	{
		if ( node.Tag == "ArkCharacterEffect" && node["Name"] is { } name )
		{
			sets[name] = node.Child( "AttachEffects" )?.Children.Where( x => !string.IsNullOrEmpty( x["ParticleEffect"] ) ).Select( x => new Worn( x["Attachment"] ?? "", x["ParticleEffect"], Of( x, "PositionOffset" ), Of( x, "RotationOffset" ) ) ).ToArray() ?? Array.Empty<Worn>();
			return;
		}
		foreach ( var child in node.Children )
			Gather( child );
	}

	static Vector3 Of( CryXml node, string name )
	{
		var x = node.Numbers( name, 3 );
		return new Vector3( x[0], x[1], x[2] );
	}

	/// <summary>An effect, or null when there's none of that name.</summary>
	public ParticleLayer Effect( string name )
	{
		lock ( made )
		{
			if ( !made.TryGetValue( name, out var layer ) )
				made[name] = layer = nodes.TryGetValue( name, out var node ) ? ParticleLayer.Read( node ) : null;
			return layer;
		}
	}

	/// <summary>What of a set goes where, or nothing when there's no such set.</summary>
	public Worn[] Set( string name ) => name is not null && sets.TryGetValue( name, out var found ) ? found : Array.Empty<Worn>();
}
