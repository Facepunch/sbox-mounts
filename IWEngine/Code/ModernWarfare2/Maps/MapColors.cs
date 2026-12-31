using System.Text.RegularExpressions;

namespace IWEngine.ModernWarfare2;

/// <summary>What the makers of a map did to the finished picture, from the file they wrote it down in.</summary>
/// <param name="Grey">How much of the colours is taken out of bright places, and <paramref name="DarkGrey"/> out of dark ones.</param>
/// <param name="Dark">What dark places are multiplied with, <paramref name="Middle"/> those in between, and <paramref name="Bright"/> bright ones.</param>
/// <param name="Glow">How strong the glow around bright things is, and above which brightness they have one.</param>
sealed record MapVision( float Contrast, float Brightness, float Grey, float DarkGrey, Vector3 Bright, Vector3 Middle, Vector3 Dark, float Glow, float GlowFrom )
{
	/// <summary>The table's sides. The shader always has 16 steps of blue next to each other, each 15/16 full.</summary>
	const int Step = 256, Steps = 16, Used = 240;

	/// <returns>Null when the file says to leave the picture alone.</returns>
	public static MapVision Read( string text )
	{
		if ( text is null ) return null;
		var values = Regex.Matches( text, "(\\S+)\\s+\"([^\"]*)\"" ).GroupBy( x => x.Groups[1].Value ).ToDictionary( x => x.Key, x => x.Last().Groups[2].Value );
		float number( string name, float usual ) => values.GetValueOrDefault( name ) is { } value ? value.ToFloat( usual ) : usual;
		Vector3 color( string name )
		{
			var parts = (values.GetValueOrDefault( name ) ?? "1 1 1").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
			return parts.Length < 3 ? Vector3.One : new( parts[0].ToFloat( 1 ), parts[1].ToFloat( 1 ), parts[2].ToFloat( 1 ) );
		}
		if ( number( "r_filmEnable", 0 ) == 0 ) return null;
		return new( number( "r_filmContrast", 1 ), number( "r_filmBrightness", 0 ), number( "r_filmDesaturation", 0 ), number( "r_filmDesaturationDark", number( "r_filmDesaturation", 0 ) ), color( "r_filmLightTint" ), values.ContainsKey( "r_filmMediumTint" ) ? color( "r_filmMediumTint" ) : (color( "r_filmLightTint" ) + color( "r_filmDarkTint" )) / 2, color( "r_filmDarkTint" ),
			number( "r_glow", 0 ) == 0 ? 0 : number( "r_glowBloomIntensity0", 0 ), number( "r_glowBloomCutoff", 1 ) );
	}

	/// <summary>The same sum as in the game's shader, which works with colours as they are on the screen.</summary>
	Vector3 Change( Vector3 color )
	{
		float light = color.x * 0.299f + color.y * 0.587f + color.z * 0.114f;
		var tint = (Dark + (Middle - Dark) * 2 * light + (Bright - Middle * 2 + Dark) * light * light) * Contrast;
		return Vector3.Lerp( color, new Vector3( light ), DarkGrey + (Grey - DarkGrey) * light, false ) * tint + new Vector3( Brightness + 0.5f - 0.5f * Contrast );
	}

	static float ToScreen( float value ) => value <= 0.0031308f ? value * 12.92f : 1.055f * MathF.Pow( value, 1 / 2.4f ) - 0.055f;
	static float FromScreen( float value ) => value <= 0.04045f ? MathF.Max( 0, value ) / 12.92f : MathF.Pow( (MathF.Min( 1, value ) + 0.055f) / 1.055f, 2.4f );

	/// <summary>What becomes of every colour, for the engine's own colour grading. Safe on any thread.</summary>
	/// <param name="bright">What the original calls gamma.</param>
	public byte[] Table( float bright )
	{
		float finish( float value ) => FromScreen( MathF.Pow( Math.Clamp( value, 0, 1 ), 1 / bright ) );
		var data = new byte[Step * Steps * Step * 8];
		Sandbox.Utility.Parallel.For( 0, Step, y =>
		{
			float green = ToScreen( MathF.Min( 1, y / (float)Used ) );
			for ( int x = 0; x < Step * Steps; x++ )
			{
				var color = Change( new( ToScreen( MathF.Min( 1, x % Step / (float)Used ) ), green, ToScreen( x / Step / (Steps - 1f) ) ) );
				int at = (y * Step * Steps + x) * 8;
				RealLight.Put( data, at, finish( color.x ) );
				RealLight.Put( data, at + 2, finish( color.y ) );
				RealLight.Put( data, at + 4, finish( color.z ) );
				RealLight.Put( data, at + 6, 1 );
			}
		} );
		return data;
	}

	public static Texture Upload( byte[] table, string name ) => Texture.Create( Step * Steps, Step, ImageFormat.RGBA16161616F ).WithName( name ).WithData<byte>( table ).Finish();
}

/// <summary>
/// Makes the camera show a map with the original's colours. Sandbox lets the eye get used to the dark and has its own
/// film look, which would undo that, so both have to wait while someone is here.
/// </summary>
[Hide]
public sealed class MapColors : Component
{
	/// <summary>How much of the game's glow the engine's own needs to look the same.</summary>
	const float GlowPower = 0.35f;

	/// <summary>Everyone's own, as the original's maps are very dark on some screens.</summary>
	[ConVar( "mw2.brightness", ConVarFlags.Saved, Help = "How bright the maps of Modern Warfare 2 are, from 0.5 to 2. 1 is like in the original." )]
	public static float Bright { get; set; } = 1;

	/// <summary>How strong lights that we make ourselves have to be: much less in these maps than in Sandbox's own.</summary>
	internal static float LightShare => _here.IsValid() ? 0.2f : 1;
	static MapColors _here;

	internal MapVision Vision { get; set; }
	internal Texture Table { get; set; }

	Tonemapping _film;
	ColorGrading _grade;
	Bloom _glow;
	/// <summary>The glow that was there before.</summary>
	readonly List<Bloom> _waiting = [];

	protected override void OnEnabled() => _here = this;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer || Scene.Camera is not { IsValid: true } camera ) return;
		if ( _film.IsValid() && _film.GameObject == camera.GameObject )
		{
			if ( !_changes && _shown != Bright && Vision is not null ) _ = ChangeBright();
			return;
		}
		Clear();
		foreach ( var other in camera.GetComponents<Bloom>().ToArray() )
		{
			other.Enabled = false;
			_waiting.Add( other );
		}
		_film = Add<Tonemapping>( camera );
		_film.Mode = Tonemapping.TonemappingMode.Linear;
		_film.AutoExposureEnabled = false;
		if ( Vision is null || Table is null ) return;
		_grade = Add<ColorGrading>( camera );
		_grade.GradingMethod = ColorGrading.GradingType.LUT;
		_grade.LookupTexture = Table;
		_grade.BlendFactor = 1;
		if ( Vision.Glow <= 0 ) return;
		_glow = Add<Bloom>( camera );
		_glow.Strength = Vision.Glow * GlowPower;
		_glow.Threshold = RealLight.Linear( Vision.GlowFrom );
		_glow.Saturation = 1;
	}

	/// <summary>The setting that the table is made for.</summary>
	float _shown = 1;
	bool _changes;

	internal static float Limited( float bright ) => Math.Clamp( bright, 0.5f, 2 );

	async Task ChangeBright()
	{
		_changes = true;
		float bright = Bright;
		byte[] table = null;
		await GameTask.RunInThreadAsync( () => table = Vision.Table( Limited( bright ) ) );
		await GameTask.MainThread();
		if ( this.IsValid() ) Table?.Update( table );
		(_shown, _changes) = (bright, false);
	}

	static T Add<T>( CameraComponent camera ) where T : Component, new()
	{
		var made = camera.AddComponent<T>();
		made.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
		return made;
	}

	void Clear()
	{
		foreach ( var made in new Component[] { _film, _grade, _glow } ) if ( made.IsValid() ) made.Destroy();
		foreach ( var other in _waiting ) if ( other.IsValid() ) other.Enabled = true;
		_waiting.Clear();
		(_film, _grade, _glow) = (null, null, null);
	}

	protected override void OnDisabled() => Clear();

	protected override void OnDestroy()
	{
		Clear();
		Table?.Dispose();
		Table = null;
	}
}
