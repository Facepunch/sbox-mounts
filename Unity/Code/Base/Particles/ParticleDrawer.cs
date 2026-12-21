namespace Unity;

/// <summary>Draws a <see cref="UnityParticleSystem"/>'s particles as quads, turned as its renderer's mode says.</summary>
internal sealed class ParticleDrawer : SceneCustomObject
{
	readonly UnityParticleSystem system;
	Sandbox.Vertex[] vertices = [];
	int[] order = [];
	(Vector3 Position, Vector3 Velocity, Vector3 Size, Vector3 Rotation, Color Color, float Frame, int Row)[] samples = [];

	public ParticleDrawer( SceneWorld world, UnityParticleSystem system ) : base( world )
	{
		this.system = system;
		Flags.IsTranslucent = true;
		Flags.IsOpaque = false;
		Flags.CastShadows = false;
	}

	/// <summary>Keeps the bounds around the particles, so the object is drawn wherever they are.</summary>
	public void Update()
	{
		int n = system.Count;
		if ( n == 0 ) { Bounds = new BBox( system.WorldPosition, 1 ); return; }
		var box = new BBox( system.WorldPosition, 1 );
		float largest = 0;
		for ( int i = 0; i < n; i++ )
		{
			var p = system.Sample( i );
			box = box.AddPoint( p.Position );
			largest = MathF.Max( largest, MathF.Max( p.Size.x, MathF.Max( p.Size.y, p.Size.z ) ) );
		}
		Bounds = box.Grow( largest * (1 + system.LengthScale) );
	}

	public override void RenderSceneObject()
	{
		int n = system.Count;
		if ( n == 0 || system.Material is null || system.System is null ) return;
		if ( vertices.Length < n * 6 ) vertices = new Sandbox.Vertex[n * 6];
		if ( order.Length < n ) order = new int[n];

		var camera = Graphics.CameraPosition;
		var view = Graphics.CameraRotation;
		float screen = 2 * MathF.Tan( Graphics.FieldOfView * 0.5f * MathF.PI / 180 );
		if ( samples.Length < n ) samples = new (Vector3, Vector3, Vector3, Vector3, Color, float, int)[n];
		for ( int i = 0; i < n; i++ ) { samples[i] = system.Sample( i ); order[i] = i; }

		// Translucent particles blend in order, the farthest first.
		if ( system.SortMode == 1 || system.SortMode == 0 )
			Array.Sort( order, 0, n, Comparer<int>.Create( ( a, b ) => samples[b].Position.DistanceSquared( camera ).CompareTo( samples[a].Position.DistanceSquared( camera ) ) ) );
		// Oldest or youngest in front: drawn last.
		else if ( system.SortMode is 2 or 3 )
			Array.Sort( order, 0, n, Comparer<int>.Create( ( a, b ) => (system.SortMode == 2 ? 1 : -1) * system.Age( a ).CompareTo( system.Age( b ) ) ) );

		var uv = system.System.UV;
		int tilesX = uv.Enabled && uv.Mode == 0 ? Math.Max( uv.TilesX, 1 ) : 1;
		int tilesY = uv.Enabled && uv.Mode == 0 ? Math.Max( uv.TilesY, 1 ) : 1;
		var objectRotation = system.WorldRotation;
		int v = 0;
		for ( int k = 0; k < n; k++ )
		{
			var p = samples[order[k]];
			var (right, up) = Axes( p, camera, view, objectRotation );
			float width = p.Size.x, height = system.System.Size3D ? p.Size.y : p.Size.x;

			// A particle may not look larger, or smaller, than the renderer's share of the view.
			float distance = MathF.Max( (p.Position - camera).Length, 1 );
			float apparent = MathF.Max( width, height ) / (distance * screen);
			if ( system.MaxParticleSize > 0 && apparent > system.MaxParticleSize ) { float f = system.MaxParticleSize / apparent; width *= f; height *= f; }
			else if ( apparent < system.MinParticleSize && apparent > 0 ) { float f = system.MinParticleSize / apparent; width *= f; height *= f; }

			if ( system.RenderMode == 1 )
			{
				// Stretched: long along the velocity, by its size and speed
				float speed = p.Velocity.Length;
				height = width * system.LengthScale + speed * system.VelocityScale;
			}
			else if ( p.Rotation.z != 0 )
			{
				// Unity turns particles clockwise as seen by the camera.
				float c = MathF.Cos( -p.Rotation.z ), s = MathF.Sin( -p.Rotation.z );
				(right, up) = (right * c + up * s, up * c - right * s);
			}

			int frame = (int)p.Frame;
			int column = frame % tilesX;
			int row = uv.Enabled && uv.AnimationType == 1 ? p.Row : frame / tilesX % tilesY;
			// Unity's sheets run from the top left, and its uv's origin is the bottom left.
			float u0 = (float)column / tilesX, u1 = (float)(column + 1) / tilesX;
			float v1 = 1 - (float)row / tilesY, v0 = 1 - (float)(row + 1) / tilesY;
			if ( system.Flip.x > 0.5f ) (u0, u1) = (u1, u0);
			if ( system.Flip.y > 0.5f ) (v0, v1) = (v1, v0);

			var center = p.Position - right * system.Pivot.x * width - up * system.Pivot.y * height;
			var r = right * width * 0.5f;
			var u = up * height * 0.5f;
			var color = (Color32)p.Color;
			var normal = Vector3.Cross( right, up ).Normal;
			Sandbox.Vertex Corner( Vector3 at, float s, float t ) => new() { Position = at, Normal = normal, Tangent = new Vector4( right, 1 ), TexCoord0 = new Vector4( s, t, 0, 0 ), Color = color };
			var a = Corner( center - r - u, u0, v0 );
			var b = Corner( center + r - u, u1, v0 );
			var c2 = Corner( center + r + u, u1, v1 );
			var d = Corner( center - r + u, u0, v1 );
			vertices[v++] = a; vertices[v++] = b; vertices[v++] = c2;
			vertices[v++] = a; vertices[v++] = c2; vertices[v++] = d;
		}
		Graphics.Draw( vertices.AsSpan( 0, v ), v, system.Material, null, Graphics.PrimitiveType.Triangles );
	}

	/// <summary>The quad's right and up, as Unity's render mode and alignment turn it.</summary>
	(Vector3 Right, Vector3 Up) Axes( (Vector3 Position, Vector3 Velocity, Vector3 Size, Vector3 Rotation, Color Color, float Frame, int Row) p, Vector3 camera, Rotation view, Rotation objectRotation )
	{
		switch ( system.RenderMode )
		{
			case 1: // stretched along the velocity, facing the camera around it
			{
				var along = p.Velocity.LengthSquared > 0 ? p.Velocity.Normal : view.Up;
				var toCamera = (camera - p.Position).Normal;
				var side = Vector3.Cross( along, toCamera );
				if ( side.LengthSquared < 1e-8f ) side = view.Right;
				return (side.Normal, -along);
			}
			case 2: // lying flat
				return (new Vector3( 0, -1, 0 ), new Vector3( 1, 0, 0 ));
			case 3: // standing up, facing the camera around the world's up
			{
				var toCamera = camera - p.Position;
				toCamera.z = 0;
				var side = toCamera.LengthSquared > 0 ? Vector3.Cross( Vector3.Up, toCamera.Normal ) : view.Right;
				return (side.Normal, Vector3.Up);
			}
		}
		switch ( system.Alignment )
		{
			case 1: // the world's axes: Unity's quad faces along its z
				return (Space.Direction( new Vector3( 1, 0, 0 ) ), Space.Direction( new Vector3( 0, 1, 0 ) ));
			case 2: // the system's own axes
				return (objectRotation * Space.Direction( new Vector3( 1, 0, 0 ) ), objectRotation * Space.Direction( new Vector3( 0, 1, 0 ) ));
			case 3: // facing the camera's position rather than its plane
			{
				var toCamera = (camera - p.Position).Normal;
				var side = Vector3.Cross( view.Up, toCamera );
				if ( side.LengthSquared < 1e-8f ) side = view.Right;
				side = side.Normal;
				return (side, Vector3.Cross( toCamera, side ).Normal);
			}
			case 4: // along the velocity
			{
				var along = p.Velocity.LengthSquared > 0 ? p.Velocity.Normal : view.Forward;
				var side = Vector3.Cross( Vector3.Up, along );
				if ( side.LengthSquared < 1e-8f ) side = view.Right;
				return (side.Normal, Vector3.Cross( along, side.Normal ));
			}
			default: // the camera's plane
				return (view.Right, view.Up);
		}
	}
}
