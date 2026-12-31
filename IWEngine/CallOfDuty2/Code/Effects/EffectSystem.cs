using CallOfDuty2.Formats;

namespace CallOfDuty2;

/// <summary>
/// Plays the game's own effects: it moves all of their particles and draws them in one go. Every machine does
/// this for itself.
/// </summary>
public sealed partial class EffectSystem : GameObjectSystem<EffectSystem>
{
	const int MostParticles = 4000, MostSceneryParticles = 2400, MostEffects = 600, MostScenery = 400, MostMarks = 80;
	const int MostTogether = 2;
	const float MarkRoom = 14, MarkTime = 25, MarkDepth = 12, FurthestMark = 2500;
	/// <summary>How many flakes a cloud has, and how far away they can be seen.</summary>
	const int Flakes = 24;
	const float FurthestFlake = 1500;
	/// <summary>How much brighter than a color lights are.</summary>
	const float LightPower = 1.5f;
	/// <summary>How soft pictures get where they touch something, by their size.</summary>
	const float Feather = 0.4f, MostFeather = 40;
	/// <summary>Pictures closer than this many times their size fade.</summary>
	const float CloseBy = 1.7f;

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
	}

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
		Listen( Stage.FinishUpdate, 10, Update, "Call of Duty 2 effects" );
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

	internal static bool Has( string name ) => Mount?.ReadEffect( name ) is not null;

	internal LiveEffect Begin( string name, Transform place, Func<Transform?> follow, int depth, float leastLife = 0, bool scenery = false, float repeat = 0 )
	{
		if ( Application.IsDedicatedServer || _effects.Count >= MostEffects || Mount is not { } mount || mount.ReadEffect( name ) is not { Length: > 0 } source ) return null;
		// Those that stay with something belong to whatever a replay shows by itself
		if ( depth == 0 && !scenery && (follow is null ? Replay.Sees( name, place ) : Replay.Hides) ) return null;
		mount.Pictures.Prepare( name );
		var effect = new LiveEffect( this, source, place, follow, depth, leastLife, scenery, repeat );
		_effects.Add( effect );
		return effect;
	}

	internal void Hear( string sound, Vector3 position )
	{
		if ( sound is not null ) Mount?.Sounds?.PlayWith( sound, position );
	}

	/// <summary>End everything that isn't a part of the map.</summary>
	internal void ClearAction()
	{
		foreach ( var effect in _effects.Where( x => !x.IsScenery ) ) effect.Clear();
		_effects.RemoveAll( x => !x.IsScenery );
		_streaks.Clear();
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
		foreach ( var particle in effect.Particles )
		{
			if ( !particle.Started ) continue;
			switch ( particle.Shape )
			{
				case EffectShape.Sound or EffectShape.Runner or EffectShape.Nothing:
					continue;
				case EffectShape.Model:
					ShowModel( mount, particle );
					continue;
				case EffectShape.Light:
					ShowLight( particle );
					continue;
				case EffectShape.Mark:
					if ( particle.Object is null ) Mark( mount, particle );
					continue;
			}
			if ( mount.Pictures?.Get( particle.Name ) is not { Material: not null } picture ) continue;
			var color = particle.Look( picture.Glows, out var size, out var turn );
			var quad = new Quad
			{
				Picture = picture,
				Shape = particle.Shape,
				Position = particle.Position,
				Along = particle.Shape == EffectShape.Oriented ? particle.Facing.Forward : particle.Direction,
				Turn = turn,
				Size = size,
				Color = color.ToColor32(),
				Frame = particle.Frame( picture.Columns, picture.Rows ),
				Distance = particle.Position.Distance( eye )
			};
			if ( particle.Shape == EffectShape.Line )
			{
				var way = particle.OtherEnd - particle.Position;
				if ( way.Length < 0.1f ) continue;
				(quad.Position, quad.Along, quad.Size) = (particle.Position + way / 2, way.Normal, new( size.x, way.Length / 2 ));
			}
			if ( particle.Shape == EffectShape.Cloud )
			{
				Scatter( quad, particle.Seed, eye );
				continue;
			}
			// Smoke in your face would be all you see
			if ( !picture.Glows && particle.Shape == EffectShape.Billboard && size.x > 0 )
			{
				float close = MathF.Min( 1, quad.Distance / (size.x * CloseBy) );
				quad.Color.a = (byte)(quad.Color.a * close * close);
			}
			if ( quad.Color.a > 0 && quad.Size.x > 0 ) _quads.Add( quad );
		}
	}

	/// <summary>Clouds are many small things around a place, such as flakes of snow.</summary>
	void Scatter( Quad cloud, int seed, Vector3 eye )
	{
		var (room, middle, small) = (cloud.Size.x, cloud.Position, new Vector2( cloud.Size.y ));
		if ( cloud.Distance - room > FurthestFlake ) return;
		var luck = new Random( seed );
		for ( int i = 0; i < Flakes; i++ )
		{
			var at = middle + new Vector3( luck.Float( -1, 1 ), luck.Float( -1, 1 ), luck.Float( -1, 1 ) ) * room;
			(cloud.Shape, cloud.Position, cloud.Size, cloud.Distance) = (EffectShape.Billboard, at, small, at.Distance( eye ));
			if ( cloud.Distance < FurthestFlake ) _quads.Add( cloud );
		}
	}

	void ShowModel( GameMount mount, EffectParticle particle )
	{
		if ( particle.Name is null || mount.Pictures?.GetModel( particle.Name ) is not { } model ) return;
		particle.Look( false, out var size, out _ );
		particle.Object ??= new SceneObject( Scene.SceneWorld, model );
		particle.Object.Transform = new Transform( particle.Position, particle.Facing, size.x <= 0 ? 1 : size.x );
	}

	void ShowLight( EffectParticle particle )
	{
		var color = particle.Look( true, out var size, out _ );
		var light = (ScenePointLight)(particle.Object ??= new ScenePointLight( Scene.SceneWorld, particle.Position, 1, Color.Black ) { ShadowsEnabled = false });
		light.Position = particle.Position;
		light.Radius = MathF.Max( 1, size.x );
		light.LightColor = color.WithAlpha( 1 ) * LightPower;
	}

	/// <summary>Leave a stain on whatever the effect looks away from.</summary>
	void Mark( GameMount mount, EffectParticle particle )
	{
		if ( mount.Pictures?.Get( particle.Name ) is not { Stain: { } picture } ) return;
		var color = particle.Look( false, out var size, out var turn );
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
