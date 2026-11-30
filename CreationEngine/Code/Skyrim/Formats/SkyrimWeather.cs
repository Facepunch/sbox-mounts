namespace CreationEngine.Formats;

/// <summary>
/// What a weather has colors for.
/// </summary>
public enum SkyrimSkyColor
{
	Upper = 0,
	FogNear = 1,
	Sunlight = 4,
	Sun = 5,
	Lower = 7,
	Horizon = 8,
	/// <summary>What effects are lit by.</summary>
	Effects = 9,
	FogFar = 12,
	/// <summary>What all colors of water are multiplied by.</summary>
	Water = 14,
}

/// <summary>
/// The weathers of a worldspace, and when its days start and end.
/// </summary>
/// <param name="Weathers">Its weather forms, and how likely each is.</param>
/// <param name="SunriseStart">When it starts to get light, in hours.</param>
/// <param name="SunriseEnd">When the day starts.</param>
/// <param name="SunsetStart">When it starts to get dark.</param>
/// <param name="SunsetEnd">When the night starts.</param>
public sealed record SkyrimClimate( IReadOnlyList<(uint Weather, int Chance)> Weathers, float SunriseStart, float SunriseEnd, float SunsetStart, float SunsetEnd )
{
	const float HoursPerStep = 10 / 60f;

	/// <summary>The sun's path isn't straight overhead. This is how far south it goes, to how far up.</summary>
	const float SouthTilt = 0.3f;

	public uint MostLikely => Weathers.OrderByDescending( x => x.Chance ).Select( x => x.Weather ).FirstOrDefault();

	public static SkyrimClimate Read( Plugin plugin, List<PluginField> fields )
	{
		const int weatherSize = 12;
		var weathers = new List<(uint, int)>();
		var times = new float[4];
		foreach ( var field in fields )
		{
			if ( field.Type == "WLST" )
			{
				for ( int i = 0; i + weatherSize <= field.Data.Length; i += weatherSize )
					weathers.Add( (plugin.FormId( field with { Data = field.Data[i..] } ), field.Int32( i + 4 )) );
			}
			if ( field.Type == "TNAM" )
			{
				for ( int i = 0; i < times.Length; i++ )
					times[i] = field.Byte( i ) * HoursPerStep;
			}
		}
		return new SkyrimClimate( weathers, times[0], times[1], times[2], times[3] );
	}

	/// <summary>How much of sunrise, day, sunset and night it is at an hour.</summary>
	public Vector4 Mix( float hour )
	{
		static float Part( float value, float start, float end ) => end > start ? Math.Clamp( (value - start) / (end - start), 0, 1 ) : value >= start ? 1 : 0;
		if ( hour < SunriseStart || hour >= SunsetEnd )
			return new Vector4( 0, 0, 0, 1 );
		if ( hour < SunriseEnd )
		{
			float part = Part( hour, SunriseStart, SunriseEnd ) * 2;
			return part < 1 ? new Vector4( part, 0, 0, 1 - part ) : new Vector4( 2 - part, part - 1, 0, 0 );
		}
		if ( hour < SunsetStart )
			return new Vector4( 0, 1, 0, 0 );
		float left = Part( hour, SunsetStart, SunsetEnd ) * 2;
		return left < 1 ? new Vector4( 0, 1 - left, left, 0 ) : new Vector4( 0, 0, 2 - left, left - 1 );
	}

	/// <summary>The direction to the sun at an hour, in the game's space. At night, it's that to the moon.</summary>
	public Vector3 DirectionToSun( float hour )
	{
		float start = SunriseStart, length = SunsetEnd - SunriseStart;
		if ( length <= 0 )
			(start, length) = (6, 14);
		float part = (hour - start) / length;
		if ( part is < 0 or > 1 )
			part = (hour < start ? hour + 24 - start - length : hour - start - length) / (24 - length);

		float angle = Math.Clamp( part, 0.02f, 0.98f ) * MathF.PI;
		return new Vector3( MathF.Cos( angle ), -SouthTilt * MathF.Sin( angle ), MathF.Sin( angle ) ).Normal;
	}
}

/// <summary>
/// A weather form, without its clouds. Colors are as they're stored, in gamma space.
/// </summary>
public sealed record SkyrimWeather
{
	public const int Times = 4;
	const int Directions = 6;

	public string EditorId { get; init; } = "";

	/// <summary>Colors of each kind at sunrise, day, sunset and night.</summary>
	IReadOnlyList<Color32> Colors { get; init; } = [];

	/// <summary>The ambient light at each of those times, as in <see cref="CellLighting"/>.</summary>
	IReadOnlyList<IReadOnlyList<Color32>> Ambient { get; init; } = [];

	/// <summary>Near, far, power and max by day, and then by night.</summary>
	Vector4 DayFog { get; init; }
	Vector4 NightFog { get; init; }

	/// <summary>The image space form at each of those times.</summary>
	public IReadOnlyList<uint> ImageSpaces { get; init; } = [];

	/// <summary>Null if it doesn't have what's needed.</summary>
	public static SkyrimWeather Read( Plugin plugin, List<PluginField> fields )
	{
		var weather = new SkyrimWeather();
		var ambient = new List<IReadOnlyList<Color32>>();

		foreach ( var field in fields )
		{
			switch ( field.Type )
			{
				case "EDID":
					weather = weather with { EditorId = field.String() };
					break;
				case "NAM0":
					weather = weather with { Colors = ReadColors( field, 0, field.Data.Length / 4 ) };
					break;
				case "DALC":
					ambient.Add( ReadColors( field, 0, Directions ) );
					break;
				case "FNAM":
					weather = weather with
					{
						DayFog = new( field.Single(), field.Single( 4 ), field.Single( 16 ), field.Single( 24 ) ),
						NightFog = new( field.Single( 8 ), field.Single( 12 ), field.Single( 20 ), field.Single( 28 ) ),
					};
					break;
				case "IMSP":
					weather = weather with { ImageSpaces = Enumerable.Range( 0, field.Data.Length / 4 ).Select( x => plugin.FormId( field with { Data = field.Data[(x * 4)..] } ) ).ToArray() };
					break;
			}
		}
		return ambient.Count < Times || weather.Colors.Count < ((int)SkyrimSkyColor.FogFar + 1) * Times ? null : weather with { Ambient = ambient };
	}

	static Color32[] ReadColors( PluginField field, int offset, int count ) => Enumerable.Range( 0, count ).Select( x => field.Color( offset + x * 4 ) ).ToArray();

	/// <summary>A color at some mix of the times.</summary>
	public Color32 ColorAt( SkyrimSkyColor kind, Vector4 mix ) => Blend( x => Colors[(int)kind * Times + x], mix );

	/// <summary>What water's colors are multiplied by, which some don't have.</summary>
	public Color32 WaterAt( Vector4 mix ) => Colors.Count >= ((int)SkyrimSkyColor.Water + 1) * Times ? ColorAt( SkyrimSkyColor.Water, mix ) : Color32.White;

	public static Color32 Blend( Func<int, Color32> colors, Vector4 mix )
	{
		var sum = Vector3.Zero;
		for ( int i = 0; i < Times; i++ )
		{
			var color = colors( i );
			sum += new Vector3( color.r, color.g, color.b ) * mix[i];
		}
		return new Color32( (byte)Math.Clamp( sum.x, 0, 255 ), (byte)Math.Clamp( sum.y, 0, 255 ), (byte)Math.Clamp( sum.z, 0, 255 ) );
	}

	/// <summary>
	/// The light and fog at some mix of the times.
	/// </summary>
	/// <param name="mix">How much of sunrise, day, sunset and night it is.</param>
	public CellLighting LightingAt( Vector4 mix )
	{
		var fog = Vector4.Lerp( DayFog, NightFog, mix.w );
		return new CellLighting
		{
			Ambient = Enumerable.Range( 0, Directions ).Select( x => Blend( time => Ambient[time][x], mix ) ).ToArray(),
			DirectionalColor = ColorAt( SkyrimSkyColor.Sunlight, mix ),
			DirectionalFade = 1,
			FogNearColor = ColorAt( SkyrimSkyColor.FogNear, mix ),
			FogFarColor = ColorAt( SkyrimSkyColor.FogFar, mix ),
			FogNear = fog.x,
			FogFar = fog.y,
			FogPower = fog.z,
			FogMax = fog.w,
		};
	}
}
