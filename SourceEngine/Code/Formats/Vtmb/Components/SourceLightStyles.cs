using System;
using System.Collections.Concurrent;

namespace Source1.Vtmb;

/// <summary>
/// Runs the map's 64 light styles as Bloodlines did: each is a pattern of letters stepped ten times a second, <c>'a'</c>
/// dark, <c>'m'</c> normal, <c>'z'</c> about double. Styles 1-11 are the stock flickers and pulses; 32 and up belong to
/// named <c>light</c>/<c>light_spot</c> entities, which <see cref="TurnOn"/>, <see cref="TurnOff"/>, <see cref="Toggle"/>
/// and <see cref="SetPattern(string, string)"/> switch by target name.
/// <para>
/// When a style's brightness changes, every lightmap rectangle lit by it is summed again from its per-style luxels and
/// uploaded (<c>R_BuildLightMap</c> on the surfaces a style dirtied). Those luxels live in <see cref="Lightmaps"/>, kept
/// out of the serialized scene; <see cref="SourceStyledLight"/> scales the real-time lights that light models.
/// </para>
/// </summary>
[Hide]
public sealed class SourceLightStyles : Component
{
	public const int StyleCount = 64;
	private const float FramesPerSecond = 10;

	/// <summary>A named light entity whose style can be switched.</summary>
	public struct Switch
	{
		public string Name { get; set; }
		public int Style { get; set; }
		/// <summary>The pattern it shows when on: its own <c>pattern</c> key, or <c>"m"</c>.</summary>
		public string OnPattern { get; set; }
	}

	/// <summary>The key of this map's styled lightmap faces in <see cref="Lightmaps"/>.</summary>
	[Property] public string LightmapKey { get; set; }
	/// <summary>Each style's starting pattern.</summary>
	[Property] public List<string> Patterns { get; set; } = [];
	[Property] public List<Switch> Switches { get; set; } = [];

	private readonly string[] _patterns = new string[StyleCount];
	private readonly float[] _values = new float[StyleCount];
	private readonly bool[] _dirty = new bool[StyleCount];
	private byte[] _buffer = [];
	private bool _started;

	/// <summary>A style's current brightness, 1 for <c>'m'</c>.</summary>
	public float Value( int style ) => (uint)style < StyleCount ? _values[style] : 1;

	public void SetPattern( int style, string pattern )
	{
		if ( (uint)style >= StyleCount )
			return;
		EnsureStarted();
		_patterns[style] = string.IsNullOrEmpty( pattern ) ? "m" : pattern;
	}

	/// <summary>Sets the pattern of every light named <paramref name="name"/>; an empty pattern is <c>"m"</c>.</summary>
	public void SetPattern( string name, string pattern ) => ForEachSwitch( name, light => SetPattern( light.Style, pattern ) );
	public void TurnOn( string name ) => ForEachSwitch( name, light => SetPattern( light.Style, light.OnPattern ) );
	public void TurnOff( string name ) => ForEachSwitch( name, light => SetPattern( light.Style, "a" ) );
	public void Toggle( string name ) => ForEachSwitch( name, light => SetPattern( light.Style, IsOn( light.Style ) ? "a" : light.OnPattern ) );

	/// <summary>Whether a switchable style is lit, as <c>CLight</c> tracks it: anything but the off pattern.</summary>
	public bool IsOn( int style ) => (uint)style < StyleCount && _patterns[style] != "a";

	private void ForEachSwitch( string name, Action<Switch> action )
	{
		foreach ( var light in Switches )
			if ( string.Equals( light.Name, name, StringComparison.OrdinalIgnoreCase ) )
				action( light );
	}

	private void EnsureStarted()
	{
		if ( _started )
			return;
		_started = true;
		for ( int style = 0; style < StyleCount; style++ )
		{
			_patterns[style] = style < Patterns.Count && !string.IsNullOrEmpty( Patterns[style] ) ? Patterns[style] : "m";
			// The lightmaps were baked at frame 0; anything else is redrawn on the first update.
			_values[style] = LightmapCodec.StyleValue( _patterns[style], 0 );
		}
	}

	protected override void OnEnabled() => EnsureStarted();

	protected override void OnUpdate()
	{
		EnsureStarted();
		int frame = (int)(Time.Now * FramesPerSecond);
		bool any = false;
		for ( int style = 0; style < StyleCount; style++ )
		{
			float value = LightmapCodec.StyleValue( _patterns[style], frame );
			_dirty[style] = value != _values[style];
			_values[style] = value;
			any |= _dirty[style];
		}

		if ( any && LightmapKey is not null && Lightmaps.TryGetValue( LightmapKey, out var faces ) )
			Redraw( faces );
	}

	private void Redraw( StyledFace[] faces )
	{
		foreach ( var face in faces )
		{
			bool dirty = false;
			foreach ( var style in face.Styles )
				dirty |= style < StyleCount && _dirty[style];
			if ( !dirty || !face.Page.IsValid() )
				continue;

			int luxels = face.Width * face.Height;
			if ( _buffer.Length < luxels * 4 )
				_buffer = new byte[luxels * 4];
			for ( int luxel = 0; luxel < luxels; luxel++ )
			{
				var color = Vector3.Zero;
				for ( int i = 0; i < face.Styles.Length; i++ )
				{
					float weight = Value( face.Styles[i] );
					if ( weight > 0 )
						color += LightmapCodec.Decode( face.Samples.AsSpan( (i * luxels + luxel) * 4, 4 ) ) * weight;
				}

				_buffer[luxel * 4] = LightmapCodec.ToTexel( color.x );
				_buffer[luxel * 4 + 1] = LightmapCodec.ToTexel( color.y );
				_buffer[luxel * 4 + 2] = LightmapCodec.ToTexel( color.z );
				_buffer[luxel * 4 + 3] = 255;
			}

			face.Page.Update( _buffer.AsSpan( 0, luxels * 4 ), face.X, face.Y, face.Width, face.Height );
		}
	}

	/// <summary>
	/// A lightmap rectangle lit by more than the static style: where it sits on its page, its style indices in lump order
	/// and, per style, its flat plane of <c>ColorRGBExp32</c> luxels.
	/// </summary>
	internal sealed record StyledFace( Texture Page, int X, int Y, int Width, int Height, byte[] Styles, byte[] Samples );

	/// <summary>Styled faces per built map, kept for as long as its scene is loaded.</summary>
	internal static readonly ConcurrentDictionary<string, StyledFace[]> Lightmaps = new( StringComparer.OrdinalIgnoreCase );
}

/// <summary>
/// A real-time map light whose brightness follows a light style, so models flicker and switch with the lightmaps
/// around them. <see cref="Color"/> is its colour at a style value of 1.
/// </summary>
[Hide]
public sealed class SourceStyledLight : Component
{
	[Property] public int Style { get; set; }
	[Property] public Color Color { get; set; }

	private SourceLightStyles _styles;
	private Light _light;
	private float _value = float.NaN;

	protected override void OnUpdate()
	{
		if ( !_styles.IsValid() )
			_styles = Scene.Get<SourceLightStyles>();
		if ( !_light.IsValid() )
			_light = GetComponent<Light>( true );
		if ( !_styles.IsValid() || !_light.IsValid() )
			return;
		float value = _styles.Value( Style );
		if ( value == _value )
			return;
		_value = value;
		_light.LightColor = new Color( Color.r * value, Color.g * value, Color.b * value );
		_light.Enabled = value > 0;
	}
}
