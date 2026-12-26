using System;

namespace CrueltySquad;

/// <summary>
/// The game's message box (UI.gd's message() and Speech.gd's speech()) on a player's screen: the line types itself out a
/// letter a physics tick (30 a second) and another tick after each space, with each letter's own sound and a talking mouth
/// beside it, then stays 3 s and fades. A new line replaces the one that's up.
/// </summary>
public sealed partial class CrueltySquadComms : Component
{
	const float Tick = 1 / 30f;
	const float Margin = 5;      // the ScrollContainer's StyleBoxFlat
	const float LineGap = 1;     // RichTextLabel's line_separation

	string _text = "";
	readonly SoundEvent[] _voice = new SoundEvent[26];
	readonly List<Texture> _mouths = [];
	int _shown, _wait, _mouth;
	float _tickTime, _alpha, _stay;
	SoundHandle _letter;

	public static void Show( GameObject player, string text )
	{
		if ( !player.IsValid() || string.IsNullOrEmpty( text ) )
			return;
		var root = player.Root;
		if ( root.Components.Get<PlayerController>( FindMode.EverythingInSelfAndDescendants ) is not { IsProxy: false } )
			return;

		var comms = root.Components.Get<CrueltySquadComms>();
		if ( !comms.IsValid() )
		{
			comms = root.AddComponent<CrueltySquadComms>();
			comms.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked;
		}
		comms._text = text;
		comms._shown = 0;
		comms._wait = 1;
		comms._stay = 3;
	}

	protected override void OnStart()
	{
		// UI.gd's message( line, true ): the CIV_FRAMES mouth (randi() % 3, so the first three of the four)...
		for ( var frame = 1; frame <= 3; frame++ )
			if ( Texture.Load( $"mount://crueltysquad/Textures/Menu/Civ_Mouth/{frame}.png.vtex" ) is { } mouth && mouth.IsValid() )
				_mouths.Add( mouth );
	}

	/// <summary>...and Sfx/Voice/A.wav to Z.wav at twice the pitch, heard the same wherever you are.</summary>
	SoundEvent Voice( int letter )
	{
		if ( _voice[letter] is not null || SoundFile.Load( $"mount://crueltysquad/Sfx/Voice/{(char)('A' + letter)}.wav.vsnd" ) is not { } file )
			return _voice[letter];
		return _voice[letter] = new SoundEvent
		{
			Sounds = [file],
			Volume = 1,
			Pitch = 2,
			Doppler = false,
			DistanceAttenuation = false,
			OcclusionEnabled = false,
			ReverbEnabled = false,
			AirAbsorption = false,
			UI = true,
		};
	}

	protected override void OnDestroy()
	{
		if ( _letter.IsValid() )
			_letter.Stop();
	}

	protected override void OnFixedUpdate()
	{
		_tickTime += Time.Delta;
		while ( _tickTime >= Tick )
		{
			_tickTime -= Tick;

			// comms.modulate = lerp( comms.modulate, comms_color, 0.1 )
			_alpha += ((_stay > 0 ? 1 : 0) - _alpha) * 0.1f;

			if ( _shown >= _text.Length )
			{
				_stay -= Tick;
				if ( _stay <= 0 && _alpha < 0.01f )
				{
					Destroy();
					return;
				}
				continue;
			}

			if ( _wait-- > 0 )
				continue;

			var c = _text[_shown++];
			_wait = c == ' ' ? 1 : 0;
			var letter = char.ToUpperInvariant( c ) - 'A';
			if ( letter < 0 || letter >= 26 )
				continue;

			if ( _mouths.Count > 0 )
				_mouth = Random.Shared.Next( _mouths.Count );
			if ( Voice( letter ) is { } sound )
			{
				if ( _letter.IsValid() )
					_letter.Stop();
				_letter = Sound.Play( sound );
			}
		}
	}

	protected override void OnUpdate()
	{
		var camera = Scene.Camera;
		if ( _alpha < 0.004f || !camera.IsValid() )
			return;

		// The UI's canvas is 1280 × 720, stretched to the screen and set in by an eighth and a tenth of it. Its far edges
		// stay at 1149 and 627, though, so the bigger the screen the smaller the canvas (UI.gd only moves the near ones).
		var size = Screen.Size;
		var scale = new Vector2( size.x / 1280f, size.y / 720f );
		var origin = new Vector2( size.x / 8f, size.y / 10f );
		var width = MathF.Max( 1149 - origin.x, 600 );
		var height = MathF.Max( 627 - origin.y, 340 );

		// UI_COMMS_CONTAINER: 1.33 parts of nothing above 0.97 of box; across, 2.15 of nothing, 1.99 of text, 0.74 of mouth.
		var top = height * 1.33f / 2.3f;
		var left = width * 2.15f / 4.88f;
		var box = new Vector2( width * 1.99f / 4.88f, height - top );
		Rect At( float x, float y, float w, float h ) => new( origin + new Vector2( x, y ) * scale, new Vector2( w, h ) * scale );
		Color Faded( float r, float g, float b, float a = 1 ) => new( r, g, b, a * _alpha );

		using var painter = camera.BeginHud();
		painter.Fill = Faded( 0.0431373f, 0.227451f, 0.156863f, 0.776471f );
		painter.Stroke = Stroke.Solid( Faded( 0, 0.964706f, 1 ), scale.y );
		painter.Rect( At( left, top, box.x, box.y ) );
		painter.Stroke = Stroke.None;

		if ( _mouth < _mouths.Count )
		{
			// Character_Portrait keeps its shape, in the top left of its share.
			var side = MathF.Min( width * 0.74f / 4.88f, box.y );
			painter.Texture( _mouths[_mouth], At( left + box.x, top, side, side ), Faded( 0, 0.996078f, 1, 0.776471f ), Sandbox.Rendering.FilterMode.Point );
		}

		DrawText( painter, origin + new Vector2( left + Margin, top + Margin ) * scale, box - Margin * 2, scale );
	}

	/// <summary>Message_Label: 20 px MingLiU-ExtB, green with a black shadow a pixel down and right, wrapped at words.</summary>
	void DrawText( Painter painter, Vector2 position, Vector2 room, Vector2 scale )
	{
		var advance = CrueltySquadHudText.Glyph( 'n' )?.Advance ?? 0;
		var tall = (CrueltySquadHudText.Glyph( 'n' )?.LineHeight ?? 0) + LineGap;
		if ( advance <= 0 )
			return;

		// Every letter's as wide as the next in MingLiU. The whole line is laid out, so words don't jump as they're typed.
		var columns = Math.Max( 1, (int)(room.x / advance) );
		var places = new (int Column, int Row)[_text.Length];
		var (column, row) = (0, 0);
		for ( var i = 0; i < _text.Length; i++ )
		{
			if ( _text[i] == '\n' )
			{
				(column, row) = (0, row + 1);
				continue;
			}
			if ( _text[i] != ' ' && (i == 0 || _text[i - 1] is ' ' or '\n') )
			{
				var end = i;
				while ( end < _text.Length && _text[end] is not (' ' or '\n') )
					end++;
				if ( column > 0 && column + end - i > columns )
					(column, row) = (0, row + 1);
			}
			if ( column >= columns && _text[i] != ' ' )
				(column, row) = (0, row + 1);
			places[i] = (column++, row);
		}

		// The game cuts off what doesn't fit; here the top moves up out of the way instead.
		var shown = Math.Min( _shown, _text.Length );
		var last = 0;
		for ( var i = 0; i < shown; i++ )
			last = Math.Max( last, places[i].Row );
		var first = Math.Max( 0, last + 1 - Math.Max( 1, (int)(room.y / tall) ) );

		foreach ( var (offset, color) in new[] { (1f, new Color( 0, 0, 0, _alpha )), (0f, new Color( 0, 1, 0.219608f, _alpha )) } )
		{
			for ( var i = 0; i < shown; i++ )
			{
				var (x, y) = places[i];
				if ( y < first || _text[i] <= ' ' )
					continue;
				CrueltySquadHudText.Glyph( _text[i] )?.Draw( painter, position + new Vector2( x * advance + offset, (y - first) * tall + offset ) * scale, scale, color );
			}
		}
	}
}
