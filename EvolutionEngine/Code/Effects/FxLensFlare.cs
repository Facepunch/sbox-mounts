using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>The glow and the streaks that a camera sees around something bright. Always faces the camera, and goes when something is in the way.</summary>
public sealed class FxLensFlare : FxElement
{
	/// <summary>The pictures of all flares are on shared pages of this many cells each way.</summary>
	const int PageCells = 8;
	/// <summary>The size of a part is in tenths of a metre.</summary>
	const float SizeUnit = 0.1f * ModelLoader.InchesPerMeter;
	/// <summary>Flares that keep their size on screen are as large as the others are from here.</summary>
	const float ReferenceDistance = 10 * ModelLoader.InchesPerMeter;
	const float FadeOutTime = 0.15f, TimeBetweenTraces = 0.05f;

	/// <summary>Cutting a cell out of a page has to read the page back from the graphics card.</summary>
	static readonly FxCache<(string Texture, int X, int Y, int Width, int Height), Sprite> _cells = new();

	sealed record Part( GameObject Object, SpriteRenderer Renderer, Vector2 Size, Color Color, float Angle, float Spin, float Distance );

	readonly List<Part> _parts = [];
	FxCurve _opacity, _width, _height;
	float _age, _lifeSpan, _depthCue, _range, _sight = -1, _sightGoal, _ending = -1;
	bool _isFirstPerson, _isDone;
	TimeUntil _nextTrace;

	public override bool IsDone => _isDone;

	internal override bool Setup( FxContext context, FxData data )
	{
		var mount = context.Mount;
		var changes = data.MaterialParams();
		if ( FxMaterials.TextureOf( mount, data.Link( "Material" ) ) is not { } page ) return false;
		_opacity = data.Curve( "OpacityByLife" );
		_width = data.Curve( "SizeOverLifeX" );
		_height = data.Is( "IndividualSizeCurves" ) ? data.Curve( "SizeOverLifeY" ) : _width;
		_lifeSpan = data.Number( "LifeSpan" );
		_depthCue = data.Number( "DepthCue", 1 ).Clamp( 0, 1 );
		_range = data.Number( "Range" ) * ModelLoader.InchesPerMeter;
		_isFirstPerson = context.IsFirstPerson;

		float size = data.Number( "Size", 1 ) * context.Scale * SizeUnit;
		float brightness = changes.GetValueOrDefault( "UnlitAtten" ) is { Length: > 0 } atten ? atten[0] : 1;
		foreach ( var item in data.List( "FlareParams" ).Items )
		{
			float Number( string key, float normal ) => item[key]?.Number ?? normal;
			var cell = (page, (int)Number( "GridX", 0 ), (int)Number( "GridY", 0 ), (int)Number( "GridSizeX", 1 ), (int)Number( "GridSizeY", 1 ));
			var sprite = _cells.Get( mount, cell, () => Cut( mount, cell ) );
			float shown = FxMaterials.Brightness( brightness * Number( "Brightness", 1 ) );
			if ( sprite is null || shown <= 0 ) continue;

			// Colours above 1 glow.
			var tint = FxData.ColorOf( FxData.NumbersOf( item["Tint"] ) ) ?? Color.White;
			var part = new GameObject( GameObject, true, "flare" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden };
			var renderer = part.AddComponent<SpriteRenderer>( false );
			renderer.Sprite = sprite;
			renderer.Additive = true;
			renderer.Lighting = false;
			renderer.Shadows = false;
			float width = size * Number( "Size", 1 );
			_parts.Add( new( part, renderer, new Vector2( width, width * Number( "Aspect", 1 ) ), new Color( tint.r * shown, tint.g * shown, tint.b * shown ),
				Number( "Orientation", 0 ), Number( "Rotating", 0 ) > 0 ? Number( "SpinRate", 0 ) : 0, Number( "Distance", 0 ) ) );
		}
		return _parts.Count > 0;
	}

	static Sprite Cut( WarframeMount mount, (string Texture, int X, int Y, int Width, int Height) cell )
	{
		if ( mount.LoadTexture( cell.Texture ) is not { } page ) return null;
		int left = cell.X * page.Width / PageCells, top = cell.Y * page.Height / PageCells;
		int width = Math.Min( cell.Width * page.Width / PageCells, page.Width - left ), height = Math.Min( cell.Height * page.Height / PageCells, page.Height - top );
		if ( width <= 0 || height <= 0 || left < 0 || top < 0 ) return null;
		var pixels = page.GetPixels();
		// Sprites take their shape from the texture, but the flare has a shape of its own.
		int side = Math.Max( width, height );
		var data = new byte[side * side * 4];
		for ( int y = 0, i = 0; y < side; y++ )
			for ( int x = 0; x < side; x++, i += 4 )
			{
				var pixel = pixels[(top + y * height / side) * page.Width + left + x * width / side];
				// The alpha multiplies the colour. Leaving that to the graphics card shows lines where it jumps.
				float multiplier = MathF.Pow( pixel.a / 255f, 1 / 2.2f );
				(data[i], data[i + 1], data[i + 2], data[i + 3]) = ((byte)(pixel.r * multiplier + 0.5f), (byte)(pixel.g * multiplier + 0.5f), (byte)(pixel.b * multiplier + 0.5f), 255);
			}
		return Sprite.FromTexture( Texture.Create( side, side ).WithData( data ).WithMips().Finish() );
	}

	public override void Finish()
	{
		// One with a life span ends by itself.
		if ( _lifeSpan <= 0 && _ending < 0 ) _ending = 0;
	}

	protected override void OnUpdate()
	{
		if ( !Active || _isDone ) return;
		_age += Time.Delta;
		if ( _ending >= 0 ) _ending += Time.Delta;
		_isDone = _lifeSpan > 0 && _age >= _lifeSpan || _ending >= FadeOutTime;
	}

	/// <summary>After everything has moved.</summary>
	protected override void OnPreRender()
	{
		if ( !Active || _parts.Count == 0 ) return;
		var camera = Scene.Camera;
		float time = _lifeSpan > 0 ? Math.Min( _age / _lifeSpan, 1 ) : 0;
		float opacity = _isDone || !camera.IsValid() ? 0 : Intensity * (_opacity?.At( time ) ?? 1) * (_ending >= 0 ? 1 - _ending / FadeOutTime : 1);
		var position = WorldPosition;
		float distance = 0;
		Vector3 direction = default;
		if ( opacity > 0 )
		{
			direction = (position - camera.WorldPosition).Normal;
			distance = position.Distance( camera.WorldPosition );
			opacity *= Sight( camera.WorldPosition, position, direction, distance );
			if ( _range > 0 && _depthCue > 0 ) opacity *= ((_range - distance) / (_range * 0.2f)).Clamp( 0, 1 );
		}
		var growth = new Vector2( _width?.At( time ) ?? 1, _height?.At( time ) ?? 1 ) * MathX.Lerp( distance / ReferenceDistance, 1, _depthCue );

		foreach ( var part in _parts )
		{
			var size = part.Size * growth;
			bool isShown = opacity > 0.001f && size.x > 0 && size.y > 0 && distance > 1;
			if ( part.Renderer.Enabled != isShown ) part.Renderer.Enabled = isShown;
			if ( !isShown ) continue;

			// Drawn nearer and smaller, which looks the same, so that the ground does not cut through it.
			float nearer = (1 - Math.Max( size.x, size.y ) * 0.5f / distance).Clamp( 0.2f, 1 );
			var place = camera.WorldPosition + direction * distance * nearer;
			// The others are on the line through the middle of the screen.
			if ( part.Distance != 0 ) place = Vector3.Lerp( place, camera.WorldPosition + camera.WorldRotation.Forward * distance * nearer, part.Distance, false );
			part.Object.WorldTransform = new Transform( place, camera.WorldRotation * Rotation.FromRoll( part.Angle + part.Spin * _age ) );
			part.Renderer.Size = size * nearer;
			part.Renderer.Color = part.Color.WithAlpha( opacity );
		}
	}

	/// <summary>How much of it nothing is in front of. Changes over a few frames, as it does in the game.</summary>
	float Sight( Vector3 camera, Vector3 position, Vector3 direction, float distance )
	{
		if ( _isFirstPerson ) return 1;
		if ( _nextTrace )
		{
			_nextTrace = TimeBetweenTraces;
			// What it is attached to is not in its way.
			float margin = Math.Min( 20, distance * 0.5f );
			bool isHidden = Scene.Trace.Ray( camera + direction * Math.Min( 8, margin ), position - direction * margin ).WithoutTags( "trigger", "player" ).Run().Hit;
			_sightGoal = isHidden ? 0 : 1;
			if ( _sight < 0 ) _sight = _sightGoal;
		}
		return _sight = _sight.Approach( _sightGoal, Time.Delta * 10 );
	}

}
