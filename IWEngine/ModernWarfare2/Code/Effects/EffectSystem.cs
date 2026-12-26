using ModernWarfareTwo.Formats;

namespace ModernWarfareTwo;

/// <summary>
/// Plays the game's own effects: it moves all of their particles and draws them in one go. Every machine does
/// this for itself.
/// </summary>
public sealed partial class EffectSystem : GameObjectSystem<EffectSystem>
{
	const int MostParticles = 4000, MostSceneryParticles = 2400, MostEffects = 600, MostScenery = 400, MostMarks = 80;
	const int MostTogether = 2;
	const float MarkRoom = 14, MarkTime = 25, MarkDepth = 12, FurthestMark = 2500;
	/// <summary>How much brighter than a color lights are.</summary>
	const float LightPower = 4;
	/// <summary>How soft pictures get where they touch something, by their size.</summary>
	const float Feather = 0.4f, MostFeather = 40;
	/// <summary>Pictures closer than this many times their size fade.</summary>
	const float CloseBy = 1.7f;
	/// <summary>How far trails are before you see them, and before you see them fully.</summary>
	const float TrailFrom = 30, TrailFull = 160;

	/// <summary>
	/// The game mixes colors as they are stored and the engine by their light, which makes the same thin smoke
	/// look a lot thicker here. This is what's left of it.
	/// </summary>
	[ConVar( "mw2.my_smoke", ConVarFlags.Saved, Help = "How thick smoke, dust and fog in effects look, in percent." )]
	public static int HazeStrength { get; set; } = 50;

	/// <summary>A picture to draw, however it's turned.</summary>
	struct Quad
	{
		public EffectPicture Picture;
		public Vector3 Position;
		/// <summary>Where a stretched one points, or which way a flat one looks.</summary>
		public Vector3 Along;
		public EffectShape Shape;
		public float Turn, Distance;
		public Vector2 Size;
		public Color32 Color;
		public Vector4 Frame;
		/// <summary>Its picture lies on its side.</summary>
		public bool Sideways;
		/// <summary>The ends of a piece of trail.</summary>
		public TrailEnd Start, End;
	}

	/// <summary>One end of a flat piece of trail, from side to side.</summary>
	record struct TrailEnd( Vector3 Left, Vector3 Right, Color32 Color, float Along );

	readonly List<LiveEffect> _effects = [];
	readonly Queue<GameObject> _marks = new();
	SceneCustomObject _drawing;
	/// <summary>Drawing can overlap with the next update, so they take turns with these.</summary>
	List<Quad> _quads = [], _shown = [];
	/// <summary>Without this the shader shows every dot of a picture up close. Only the engine's own lines know its number.</summary>
	int _smooth;

	int FindSmooth()
	{
		var line = new SceneLineObject( Scene.SceneWorld ) { SamplerState = new() { Filter = Sandbox.Rendering.FilterMode.Trilinear } };
		int index = line.Attributes.GetInt( "SamplerIndex" );
		line.Delete();
		return index;
	}

	readonly RenderAttributes _cover = new(), _glow = new();
	int _particles;

	static GameMount Mount => Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount;
	internal bool HasRoom( bool scenery ) => _particles++ < (scenery ? MostSceneryParticles : MostParticles);
	internal int Count => _effects.Count;
	internal int Particles => _effects.Sum( x => x.Particles.Count );

	public EffectSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.FinishUpdate, 10, Update, "Modern Warfare 2 effects" );
		_glow.SetCombo( "D_BLEND", 1 );
	}

	/// <summary>Play an effect in a place, pointing up unless told otherwise.</summary>
	internal static LiveEffect Play( Scene scene, string name, Vector3 position, Vector3? forward = null ) =>
		Get( scene )?.Begin( name, new Transform( position, Rotation.LookAt( forward ?? Vector3.Up ) ), null, 0 );

	internal static LiveEffect Play( Scene scene, string name, Transform place ) => Get( scene )?.Begin( name, place, null, 0 );

	/// <summary>Play an effect that stays with something, until that has no place any more.</summary>
	internal static LiveEffect PlayOn( Scene scene, string name, Func<Transform?> follow, float leastLife = 0 ) =>
		follow() is { } place ? Get( scene )?.Begin( name, place, follow, 0, leastLife ) : null;

	/// <summary>Play something that belongs to the map, which has to leave room for the rest.</summary>
	/// <param name="repeat">Start it anew after so many seconds, if it can do that by itself.</param>
	internal static LiveEffect PlayScenery( Scene scene, string name, Transform place, float repeat = 0 ) => Get( scene ) is { } system && system.Count < MostScenery ? system.Begin( name, place, null, 0, 0, true, repeat ) : null;

	internal static bool Has( string name ) => Mount?.FindEffect( name ) is not null;

	internal LiveEffect Begin( string name, Transform place, Func<Transform?> follow, int depth, float leastLife = 0, bool scenery = false, float repeat = 0 )
	{
		if ( Application.IsDedicatedServer || _effects.Count >= MostEffects || Mount is not { } mount || mount.FindEffect( name ) is not { } source ) return null;
		if ( depth == 0 && !scenery && (follow is null ? Replay.Sees( name, place ) : Replay.Hides) ) return null;
		mount.Pictures.Prepare( name );
		var effect = new LiveEffect( this, source, place, follow, depth, leastLife, scenery, repeat );
		_effects.Add( effect );
		return effect;
	}

	/// <summary>Take away everything that does not belong to the map.</summary>
	internal void ClearAction()
	{
		foreach ( var effect in _effects.Where( x => !x.IsScenery ) ) effect.Clear();
		_effects.RemoveAll( x => !x.IsScenery );
		_streaks.Clear();
	}

	internal void Hear( string sound, Vector3 position )
	{
		if ( sound is not null ) Mount?.Sounds?.PlayWith( sound, position );
	}

	void Update()
	{
		if ( _effects.Count == 0 && _streaks.Count == 0 && _shown.Count == 0 ) return;
		if ( Mount is not { IsMounted: true } mount )
		{
			foreach ( var effect in _effects ) effect.Clear();
			_effects.Clear();
			_streaks.Clear();
			_shown = [];
			return;
		}
		_particles = Particles;
		float delta = MathF.Min( Time.Delta, 0.1f );
		// Those that begin meanwhile are at the end
		for ( int i = 0; i < _effects.Count; i++ ) _effects[i].Update( delta );
		_effects.RemoveAll( x => x.Done );

		var eye = Scene.Camera.IsValid() ? Scene.Camera.WorldPosition : Vector3.Zero;
		_quads.Clear();
		foreach ( var effect in _effects ) Collect( mount, effect, eye );
		CollectStreaks( mount, delta, eye );
		// Far ones first, but with the same picture together, as every change of picture takes time
		_quads = _quads.GroupBy( x => x.Picture ).Select( x => x.OrderByDescending( q => q.Distance ).ToArray() )
			.OrderBy( x => x[0].Picture.Glows ).ThenByDescending( x => x[0].Distance ).SelectMany( x => x ).ToList();
		(_quads, _shown) = (_shown, _quads);
		if ( _drawing is null ) _smooth = FindSmooth();
		_drawing ??= new SceneCustomObject( Scene.SceneWorld ) { RenderOverride = Draw, Flags = { IsTranslucent = true, IsOpaque = false, CastShadows = false } };
		_drawing.Bounds = BBox.FromPositionAndSize( eye, 40000 );
		_drawing.RenderingEnabled = _shown.Count > 0;
	}

	void Collect( GameMount mount, LiveEffect effect, Vector3 eye )
	{
		EffectParticle last = null;
		foreach ( var particle in effect.Particles )
		{
			if ( !particle.Started ) continue;
			var element = particle.Element;
			switch ( element.Shape )
			{
				case EffectShape.Sound or EffectShape.Runner or EffectShape.Cloud:
					continue;
				case EffectShape.Model:
					ShowModel( mount, particle );
					continue;
				case EffectShape.OmniLight or EffectShape.SpotLight:
					ShowLight( particle );
					continue;
				case EffectShape.Mark:
					if ( particle.Object is null ) Mark( mount, particle );
					continue;
			}
			if ( mount.Pictures?.Get( particle.Material ) is not { Material: not null } picture ) continue;
			var color = particle.Look( picture.Glows, out var size, out _, out var turn );
			if ( picture.Glows ) color = new Color( color.r * effect.Power, color.g * effect.Power, color.b * effect.Power, MathF.Min( 1, color.a * effect.Power ) );
			if ( picture.IsHaze && !effect.Hides ) color = color.WithAlpha( color.a * Math.Clamp( HazeStrength, 0, 100 ) / 100 );
			var quad = new Quad
			{
				Picture = picture,
				Shape = element.Shape,
				Position = particle.Position,
				Along = element.Shape == EffectShape.Oriented ? particle.Facing.Forward : particle.Direction,
				Turn = turn,
				Size = size,
				Color = color.ToColor32(),
				Frame = particle.Frame(),
				Distance = particle.Position.Distance( eye )
			};
			if ( element.Shape == EffectShape.Trail )
			{
				var from = last;
				last = particle;
				if ( element.Trail is { } trail ) AddTrail( trail, from?.Element == element ? from : null, particle, quad, picture.Glows ? effect.Power : 1 );
				continue;
			}
			// Smoke in your face would be all you see
			if ( !picture.Glows && element.Shape == EffectShape.Billboard && size.x > 0 )
			{
				float close = MathF.Min( 1, quad.Distance / (size.x * CloseBy) );
				quad.Color.a = (byte)(quad.Color.a * close * close);
			}
			if ( color.a > 0.004f && quad.Size.x != 0 ) _quads.Add( quad );
		}
	}

	/// <summary>
	/// From one point to the next. A trail isn't flat, but a few strips through each other, so it can be seen from any side.
	/// Its picture repeats along the way.
	/// </summary>
	void AddTrail( EffectTrail trail, EffectParticle from, EffectParticle to, Quad quad, float power )
	{
		float length = from is null ? 0 : from.Position.Distance( to.Position );
		// They spread out as they go. The last one keeps its spot, so the picture doesn't jump when others are gone.
		if ( from is not null ) to.Along = from.Along + length;
		if ( from is null || length < 0.1f || length > MathF.Max( 200, trail.Split * 2 ) ) return;
		float passed = trail.Scroll == 0 ? 0 : Time.Now * 1000 / trail.Scroll % 1, repeat = MathF.Max( 1, trail.Repeat );
		var facing = Rotation.LookAt( to.Position - from.Position );
		TrailEnd End( EffectParticle at, TrailPart left, TrailPart right )
		{
			var color = at.Look( quad.Picture.Glows, out var size, out _, out _ );
			Vector3 Corner( TrailPart part ) => at.Position + (facing.Right * part.X + facing.Up * part.Y) * size.x;
			// From up close you'd see the edges of the strips
			float close = Scene.Camera.IsValid() ? Math.Clamp( (at.Position.Distance( Scene.Camera.WorldPosition ) - TrailFrom) / (TrailFull - TrailFrom), 0, 1 ) : 1, light = quad.Picture.Glows ? power * close : power;
			return new( Corner( left ), Corner( right ), new Color( color.r * light, color.g * light, color.b * light, MathF.Min( 1, color.a * power * close ) ).ToColor32(), at.Along / repeat + passed );
		}
		quad.Position = (from.Position + to.Position) / 2;
		// Every strip is there twice, once for either side, but both can be seen from anywhere
		for ( int i = 0; i + 1 < trail.Parts.Length; i += 4 )
		{
			var (left, right) = (trail.Parts[i], trail.Parts[i + 1]);
			(quad.Start, quad.End) = (End( from, left, right ), End( to, left, right ));
			quad.Frame = new( left.Across, 0, right.Across, 0 );
			_quads.Add( quad );
		}
	}

	void ShowModel( GameMount mount, EffectParticle particle )
	{
		if ( particle.Name is null || mount.Pictures?.GetModel( particle.Name ) is not { } model ) return;
		particle.Look( false, out _, out var scale, out _ );
		particle.Object ??= new SceneObject( Scene.SceneWorld, model );
		particle.Object.Transform = new Transform( particle.Position, particle.Facing, scale <= 0 ? 1 : scale );
	}

	void ShowLight( EffectParticle particle )
	{
		var color = particle.Look( true, out var size, out _, out _ );
		var light = (ScenePointLight)(particle.Object ??= new ScenePointLight( Scene.SceneWorld, particle.Position, 1, Color.Black ) { ShadowsEnabled = false });
		light.Position = particle.Position;
		light.Radius = MathF.Max( 1, size.x );
		light.LightColor = color.WithAlpha( 1 ) * (color.a * LightPower * MapColors.LightShare);
	}

	/// <summary>Leave a stain on whatever the effect looks away from.</summary>
	void Mark( GameMount mount, EffectParticle particle )
	{
		if ( mount.Pictures?.Get( particle.Material ) is not { Stain: { } picture } ) return;
		var color = particle.Look( false, out var size, out _, out var turn );
		particle.Age = particle.Life;
		if ( Scene.Camera.IsValid() && Scene.Camera.WorldPosition.Distance( particle.Position ) > FurthestMark ) return;
		// More on top of these would only make it a solid blot
		if ( _marks.Count( x => x.IsValid() && x.WorldPosition.Distance( particle.Position ) < MarkRoom ) >= MostTogether ) return;
		var stain = new GameObject( true, "Stain" ) { WorldTransform = new Transform( particle.Position, Rotation.LookAt( -particle.Facing.Forward ) * Rotation.FromRoll( turn.RadianToDegree() ) ) };
		stain.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		var decal = stain.AddComponent<Decal>();
		decal.Decals = picture;
		decal.ColorTint = color;
		decal.Size = size * 2;
		decal.Depth = MarkDepth;
		stain.AddComponent<TemporaryEffect>().DestroyAfterSeconds = MarkTime;
		_marks.Enqueue( stain );
		while ( _marks.Count > MostMarks ) _marks.Dequeue()?.Destroy();
	}

	void Draw( SceneObject self )
	{
		var quads = _shown;
		var eye = Graphics.CameraPosition;
		var (right, up) = (Graphics.CameraRotation.Right, Graphics.CameraRotation.Up);
		for ( int first = 0; first < quads.Count; )
		{
			var picture = quads[first].Picture;
			int end = first;
			while ( end < quads.Count && quads[end].Picture == picture ) end++;
			var vertices = new Vertex[(end - first) * 6];
			for ( int i = first; i < end; i++ ) Build( quads[i], eye, right, up, vertices.AsSpan( (i - first) * 6, 6 ) );
			var attributes = picture.Glows ? _glow : _cover;
			attributes.Set( "SamplerIndex", _smooth );
			attributes.Set( "g_DepthFeather", MathF.Min( quads[first].Size.x * Feather, MostFeather ) );
			Graphics.Draw( vertices.AsSpan(), vertices.Length, picture.Material, attributes, Graphics.PrimitiveType.Triangles );
			first = end;
		}
	}

	static void Build( in Quad quad, Vector3 eye, Vector3 right, Vector3 up, Span<Vertex> into )
	{
		var toEye = (eye - quad.Position).Normal;
		if ( quad.Shape == EffectShape.Trail )
		{
			var (start, end) = (quad.Start, quad.End);
			var across = new Vector4( (end.Right - end.Left).Normal, 1 );
			Vertex Edge( Vector3 at, TrailEnd of, float side ) => new() { Position = at, Normal = toEye, Tangent = across, Color = of.Color, TexCoord0 = new Vector4( of.Along, side, 0, 0 ) };
			var (p, q) = (Edge( end.Left, end, quad.Frame.x ), Edge( end.Right, end, quad.Frame.z ));
			var (r, s) = (Edge( start.Right, start, quad.Frame.z ), Edge( start.Left, start, quad.Frame.x ));
			(into[0], into[1], into[2], into[3], into[4], into[5]) = (p, q, r, p, r, s);
			return;
		}
		var (x, y, middle) = (right, up, quad.Position);
		switch ( quad.Shape )
		{
			case EffectShape.Line or EffectShape.Tail:
				y = quad.Along;
				x = y.Cross( toEye ).Normal;
				if ( quad.Shape == EffectShape.Tail ) middle -= y * quad.Size.y;
				break;
			case EffectShape.Oriented:
				var facing = Rotation.LookAt( quad.Along );
				// As seen by someone it faces
				(x, y) = (facing.Left, facing.Up);
				break;
		}
		if ( quad.Turn != 0 && quad.Shape is not (EffectShape.Line or EffectShape.Tail) )
		{
			var (sin, cos) = (MathF.Sin( quad.Turn ), MathF.Cos( quad.Turn ));
			(x, y) = (x * cos + y * sin, y * cos - x * sin);
		}
		x *= quad.Size.x;
		y *= quad.Size.y;
		var tangent = new Vector4( x.Normal, 1 );
		var (color, frame, sideways) = (quad.Color, quad.Frame, quad.Sideways);
		Vertex Corner( Vector3 at, float u, float v ) => new() { Position = at, Normal = toEye, Tangent = tangent, Color = color, TexCoord0 = sideways ? new Vector4( v, u, 0, 0 ) : new Vector4( u, v, 0, 0 ) };
		var a = Corner( middle - x + y, frame.x, frame.y );
		var b = Corner( middle + x + y, frame.z, frame.y );
		var c = Corner( middle + x - y, frame.z, frame.w );
		var d = Corner( middle - x - y, frame.x, frame.w );
		(into[0], into[1], into[2], into[3], into[4], into[5]) = (a, b, c, a, c, d);
	}

	public override void Dispose()
	{
		foreach ( var effect in _effects ) effect.Clear();
		_effects.Clear();
		_drawing?.Delete();
		_drawing = null;
		base.Dispose();
	}
}
