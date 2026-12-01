using System;
using System.Text;

namespace Source1.R2;

/// <summary>
/// A Titanfall 2 gun's ammo counter screen as the game draws it: the script's UiData *_ammo_counter RUI, run by its compiled
/// code (<see cref="RuiCode"/>) on the arguments the script binds, painted into a texture each frame and shown on the
/// viewmodel's RUI mesh, whose faces map parts of the RUI canvas onto the gun. It is drawn as the gun is: in the gun's model
/// space, through the gun renderer's transform with the viewmodel lens's non-uniform stretch (ViewModel.ApplyLens), posed by
/// the bone for the same frame.
/// </summary>
[Hide]
public sealed class AmmoCounter : Component
{
	/// <summary>The screen's texture size over its RUI canvas size.</summary>
	const float Supersample = 2;

	BaseCombatWeapon _weapon;
	SkinnedModelRenderer _gun;
	ViewModel _view;
	RuiMeshes.Mesh _mesh;
	Mesh _built;
	ModelRenderer _renderer;
	readonly List<Vertex> _vertices = [];
	RuiState _state;
	Action<RuiState> _code;
	Dictionary<string, string> _args;
	Texture _target;
	TimeSince _alive;

	/// <summary>Puts the counters on the viewmodel; false while its model or the game's assets aren't ready, to be tried again.</summary>
	internal static bool Build( ViewModel view, BaseCombatWeapon weapon, IEnumerable<WeaponScriptData.UiCounter> counters, SourceGameMount mount )
	{
		if ( view.Renderer is not { Model: { IsError: false } model } renderer || (mount as Mount)?.Assets is not { } assets ) return false;
		if ( !model.ResourcePath.Contains( "ptpov_", StringComparison.OrdinalIgnoreCase ) ) return false;
		var path = model.ResourcePath;
		if ( path.StartsWith( "mount://", StringComparison.OrdinalIgnoreCase ) ) path = path[(path.IndexOf( '/', "mount://".Length ) + 1)..];
		if ( path.EndsWith( ".vmdl", StringComparison.OrdinalIgnoreCase ) ) path = path[..^".vmdl".Length];
		foreach ( var counter in counters )
		{
			var name = counter.Ui.Replace( "ui/", "" );
			if ( RuiCode.Find( name ) is not { } code || assets.GetRui( name ) is not { } rui ) continue;
			if ( RuiMeshes.Find( mount, path, counter.Mesh ) is not { Faces.Length: > 0 } mesh || mesh.Bone < 0 || mesh.Bone >= model.BoneCount )
				continue;
			var go = new GameObject( renderer.GameObject, false, name );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			var component = go.AddComponent<AmmoCounter>();
			component._weapon = weapon;
			component._state = new RuiState( rui );
			component._code = code;
			component._args = counter.Args;
			component.Screen( mesh, renderer, view );
			go.Enabled = true;
		}
		return true;
	}

	/// <summary>
	/// The mesh's faces as quads (the fourth corner completes the parallelogram), each mapping its corners into the canvas. The
	/// screen sits on the gun renderer with no offset, so it is drawn through the gun's own transform, viewmodel lens stretch
	/// included, and its corners are put in the gun's model space from the bone's pose each time the lens is applied.
	/// </summary>
	void Screen( RuiMeshes.Mesh mesh, SkinnedModelRenderer gun, ViewModel view )
	{
		_gun = gun;
		_mesh = mesh;
		_view = view;
		var size = _state.Asset.Size;
		// Painted at twice the RUI's canvas size (most are 256): a face often shows only part of the canvas, close to the eye.
		_target = Texture.CreateRenderTarget().WithSize( (int)(size.x * Supersample), (int)(size.y * Supersample) )
			.WithFormat( ImageFormat.RGBA16161616F ).Create( $"rui/{_state.Asset.Name}" );
		var material = Material.Create( $"rui_{_state.Asset.Name}_{Id}", "shaders/source1/r2_model.shader" );
		// Premultiplied, as the canvas is painted: the colour through emissive, coverage through the albedo's alpha.
		material.SetFeature( "F_TRANSLUCENT", 1 );
		material.SetFeature( "F_DOUBLE_SIDED", 1 );
		// Drawn without depth, so it never fights the gun's own screen (ammo_counter_screen_bg) it lies on.
		material.SetFeature( "F_NO_DEPTH_TEST", 1 );
		material.Set( "g_flR2Unlit", 1f );
		material.Set( "g_flUseColorAlpha", 1f );
		material.Set( "g_tColor", _target );
		material.Set( "g_vR2AlbedoTint", new Vector4( 0, 0, 0, 1 ) );
		material.Set( "g_tEmissive", _target );
		material.Set( "g_vR2EmissiveTint", new Vector4( 1, 1, 1, 0 ) );
		material.Set( "g_tOpacity", Texture.White );

		Vertices( BonePose() );
		// Everywhere in front of the eye the gun's screens get to (the viewmodel's model space is the eye's, forward along x). Fitted
		// to the corners it would follow whatever pose the gun had when this was built, such as halfway through being drawn, and a
		// box around the eye crosses the near plane, which the culling drops at most angles.
		var bounds = new BBox( new Vector3( 2, -64, -64 ), new Vector3( 96, 64, 64 ) );
		_built = new Mesh( material );
		_built.CreateVertexBuffer( _vertices.Count, _vertices );
		_built.Bounds = bounds;
		var renderer = _renderer = AddComponent<ModelRenderer>();
		renderer.Model = Model.Builder.AddMesh( _built ).WithViewBounds( bounds ).Create();
		MatchLayers();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		view.LensApplied += OnLensApplied;
	}

	/// <summary>
	/// Drawn in whatever layers the gun is. The viewmodel only moves the gun into the overlay once it has configured its
	/// sequences, which can be after the screens are built, so they follow it rather than copying it once.
	/// </summary>
	void MatchLayers()
	{
		if ( !_renderer.IsValid() || !_gun.IsValid() ) return;
		if ( _renderer.RenderOptions.Game != _gun.RenderOptions.Game ) _renderer.RenderOptions.Game = _gun.RenderOptions.Game;
		if ( _renderer.RenderOptions.Overlay != _gun.RenderOptions.Overlay ) _renderer.RenderOptions.Overlay = _gun.RenderOptions.Overlay;
	}

	/// <summary>
	/// The bone in the gun's model space, the way ViewModel.DrawnPosition reads the muzzle: the scene model's pose is still
	/// relative to the scene model's own transform from before the viewmodel was placed and stretched this frame, so it is taken
	/// back through that transform (positions with its scale), not through the GameObject's current one.
	/// </summary>
	Transform BonePose()
	{
		if ( !_gun.IsValid() || _gun.SceneModel is not { } scene || !scene.IsValid() ) return global::Transform.Zero;
		var world = scene.GetBoneWorldTransform( _mesh.Bone );
		return new Transform( scene.Transform.PointToLocal( world.Position ), scene.Transform.Rotation.Inverse * world.Rotation );
	}

	/// <summary>The faces' corners in the gun's model space for the bone's pose, exactly on the RUI mesh.</summary>
	void Vertices( Transform bone )
	{
		_vertices.Clear();
		for ( var f = 0; f < _mesh.Faces.Length; f++ )
		{
			var face = _mesh.Faces[f];
			var (a, b, c) = (_mesh.Vertices[face.A], _mesh.Vertices[face.B], _mesh.Vertices[face.C]);
			var normal = Vector3.Cross( b - a, c - a ).Normal;
			var corners = new[] { (a, face.Uv[0]), (b, face.Uv[1]), (c, face.Uv[2]), (FourthCorner( a, b, c, face.Uv ), face.Uv[3]) };
			var worldNormal = bone.Rotation * normal;
			var tangent = Vector3.Cross( worldNormal, Vector3.Up ).Normal;
			foreach ( var i in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3] )
				_vertices.Add( new Vertex( bone.PointToWorld( corners[i].Item1 ), worldNormal, tangent, corners[i].Item2 ) );
		}
	}

	/// <summary>
	/// A face's fourth corner, where its canvas UV falls on the plane its three stored corners map out. Most faces are
	/// parallelograms (this is then a + c - b) and some are triangles (their fourth UV repeats the third), but the L-STAR's
	/// screen has a trapezoid, which a + c - b gets wrong.
	/// </summary>
	static Vector3 FourthCorner( Vector3 a, Vector3 b, Vector3 c, Vector2[] uv )
	{
		var (du1, du2) = (uv[1] - uv[0], uv[2] - uv[0]);
		var det = du1.x * du2.y - du1.y * du2.x;
		if ( MathF.Abs( det ) < 1e-6f ) return a + c - b;
		var u = ((b - a) * du2.y - (c - a) * du1.y) / det;
		var v = ((c - a) * du1.x - (b - a) * du2.x) / det;
		var d = uv[3] - uv[0];
		return a + u * d.x + v * d.y;
	}

	/// <summary>Right after the viewmodel is placed and stretched for the frame: the screen takes the bone's pose for this frame.</summary>
	void OnLensApplied( CameraView view, float stretch )
	{
		if ( _built is null || !_gun.IsValid() ) return;
		MatchLayers();
		Vertices( BonePose() );
		_built.SetVertexBufferData( _vertices );
	}

	protected override void OnUpdate()
	{
		if ( _state is null || _target is null || !_weapon.IsValid() ) return;
		foreach ( var (arg, variable) in _args )
			_state.Arg( arg, Value( variable ) );
		_state.Time = _alive;
		_code( _state );
		using var painter = Painter.Begin( _target );
		painter.Clear( Color.Transparent );
		RuiRenderer.Draw( painter, _state, new Rect( 0, 0, _target.Width, _target.Height ), linear: true );
	}

	/// <summary>The client vars the scripts bind (client.dll's crosshair and RUI var table), from this gun.</summary>
	float Value( string variable ) => variable.ToLowerInvariant() switch
	{
		"weapon_ammo" => _weapon.Clip1,
		"weapon_clipsize" => Math.Max( _weapon.PrimaryClipSize, 0 ),
		"weapon_ammofrac" or "progress_weapon_clip_ammo_frac" => _weapon.PrimaryClipSize > 0 ? _weapon.Clip1 / (float)_weapon.PrimaryClipSize : 1,
		"weapon_stockpileclipcount" or "weapon_clipcount" => _weapon.PrimaryClipSize > 0 ? _weapon.Ammo1 / _weapon.PrimaryClipSize : 0,
		"player_zoomfrac" => (_weapon as Firearm)?.Aim ?? 0,
		"weapon_is_reloading" => _weapon.IsReloading ? 1 : 0,
		"weapon_is_active" => _weapon.IsActive ? 1 : 0,
		"progress_ready_to_fire_frac" => 1,
		// The campaign's lifetime_shots_default is <KEEP_DEFAULT>: unlimited, which the L-STAR's screen reads as -1.
		"weapon_lifetime_shots" => -1,
		"weapon_is_firing" => (_weapon as Firearm)?.Firing == true ? 1 : 0,
		"weapon_is_incooldown" => _weapon.PrimaryClipSize > 0 && _weapon.Clip1 <= 0 ? 1 : 0,
		_ => 0,
	};

	protected override void OnDestroy()
	{
		if ( _view.IsValid() ) _view.LensApplied -= OnLensApplied;
		_target?.Dispose();
		_target = null;
	}
}

/// <summary>
/// A Respawn MDL's RUI meshes (v53 studiohdr: count at 0x128, offset at 0x12c), the surfaces its RUIs draw on. Each header
/// entry is a name hash and the record's offset from the entry; a record has its parent, vertex and face counts, then offsets
/// to its parent bones (shorts), vertices (a parent slot and a position in that bone's space), faces (three vertex indices:
/// two corners and the one between them) and face UVs (the four corners' canvas u, then v), and its name at 0x20.
/// Read once per model from the mounted file; vertices are taken in the first parent's space.
/// </summary>
static class RuiMeshes
{
	public readonly record struct Face( int A, int B, int C, Vector2[] Uv );
	public readonly record struct Mesh( int Bone, Vector3[] Vertices, Face[] Faces );

	static readonly Dictionary<string, Dictionary<string, Mesh>> Cache = new( StringComparer.OrdinalIgnoreCase );

	public static Mesh? Find( SourceGameMount mount, string model, string name )
	{
		// Entries without faces are from before they were read (a hotloaded session).
		if ( !Cache.TryGetValue( model, out var meshes ) || meshes.Values.Any( m => m.Faces is null ) ) Cache[model] = meshes = Read( mount, model );
		return meshes.TryGetValue( name, out var mesh ) ? mesh : null;
	}

	static Dictionary<string, Mesh> Read( SourceGameMount mount, string model )
	{
		var meshes = new Dictionary<string, Mesh>( StringComparer.OrdinalIgnoreCase );
		if ( mount is null || !mount.TryOpenContentFile( model, out var stream ) ) return meshes;
		byte[] b;
		using ( stream )
		{
			var copy = new MemoryStream();
			stream.CopyTo( copy );
			b = copy.ToArray();
		}
		int I( int at ) => BitConverter.ToInt32( b, at );
		float F( int at ) => BitConverter.ToSingle( b, at );
		short S( int at ) => BitConverter.ToInt16( b, at );
		try
		{
			if ( I( 4 ) != 53 ) return meshes;
			var (count, offset) = (I( 0x128 ), I( 0x12c ));
			for ( var i = 0; i < count; i++ )
			{
				var entry = offset + i * 8;
				var record = entry + I( entry + 4 );
				var (vertexCount, faceCount) = (I( record + 4 ), I( record + 8 ));
				var (parents, vertices, map, uvs) = (record + I( record + 12 ), record + I( record + 16 ), record + I( record + 20 ), record + I( record + 24 ));
				var end = Array.IndexOf( b, (byte)0, record + 0x20 );
				var name = Encoding.ASCII.GetString( b, record + 0x20, end - (record + 0x20) );
				var points = new Vector3[vertexCount];
				for ( var v = 0; v < vertexCount; v++ )
					points[v] = new Vector3( F( vertices + v * 16 + 4 ), F( vertices + v * 16 + 8 ), F( vertices + v * 16 + 12 ) );
				var faces = new Face[faceCount];
				for ( var f = 0; f < faceCount; f++ )
				{
					var uv = new Vector2[4];
					for ( var k = 0; k < 4; k++ ) uv[k] = new Vector2( F( uvs + f * 32 + k * 4 ), F( uvs + f * 32 + 16 + k * 4 ) );
					faces[f] = new Face( S( map + f * 6 ), S( map + f * 6 + 2 ), S( map + f * 6 + 4 ), uv );
				}
				meshes[name] = new Mesh( S( parents ), points, faces );
			}
		}
		catch ( Exception e ) when ( e is ArgumentException or IndexOutOfRangeException )
		{
			Log.Trace( $"{model}: RUI meshes were not read: {e.Message}" );
		}
		return meshes;
	}
}
