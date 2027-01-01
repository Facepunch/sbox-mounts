using System;
using System.Globalization;
using System.Text;

namespace Source1.R2;

/// <summary>
/// A Titanfall 2 gun's ammo counter screen as the game draws it: the script's UiData *_ammo_counter RUI, run by its compiled
/// code (<see cref="RuiCode"/>) on the arguments the script binds, painted into a texture each frame and shown on the
/// viewmodel's RUI mesh, whose faces map parts of the RUI canvas onto the gun. The mesh is skinned to its bone and bone
/// merged onto the gun, so it is posed, placed and lens stretched (ViewModel.ApplyLens) exactly as the gun is.
/// </summary>
[Hide]
public sealed class AmmoCounter : Component
{
	/// <summary>The screen's texture size over its RUI canvas size.</summary>
	const float Supersample = 2;

	BaseCombatWeapon _weapon;
	SkinnedModelRenderer _gun;
	SkinnedModelRenderer _renderer;
	RuiState _state;
	Action<RuiState> _code;
	Dictionary<string, string> _args;
	Texture _target;

	/// <summary>Destroys any existing RUI screens on the viewmodel and builds the current script's set (e.g. after mods apply).</summary>
	internal static bool Rebuild( ViewModel view, BaseCombatWeapon weapon, IEnumerable<WeaponScriptData.UiCounter> counters, SourceGameMount mount )
	{
		if ( view?.Renderer is not { Model: { IsError: false } model } renderer || (mount as Mount)?.Assets is null ) return false;
		if ( !model.ResourcePath.Contains( "ptpov_", StringComparison.OrdinalIgnoreCase ) ) return false;
		foreach ( var existing in renderer.GameObject.GetComponentsInChildren<AmmoCounter>( true ).ToArray() )
		{
			if ( !existing.IsValid() ) continue;
			existing.GameObject.Enabled = false;
			existing.GameObject.Destroy();
		}
		return Build( view, weapon, counters, mount );
	}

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
			if ( RuiMeshes.Find( mount, path, counter.Mesh ) is not { Faces.Length: > 0, Bones.Length: > 0 } mesh
				|| mesh.Bones.Any( b => b < 0 || b >= model.BoneCount ) )
				continue;

			var go = new GameObject( renderer.GameObject, false, name );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.NoInterpolation;
			var component = go.AddComponent<AmmoCounter>();
			component._weapon = weapon;
			component._state = new RuiState( rui );
			component._code = code;
			component._args = counter.Args;
			// EVA-8 names the zoom input zoomFrac, but its lower panel exposes only vis.
			if ( name == "w1128_ammo_counter" && counter.Args.TryGetValue( "zoomFrac", out var zoomSource ) )
			{
				component._args = new( counter.Args, StringComparer.OrdinalIgnoreCase );
				component._args.Remove( "zoomFrac" );
				component._args["vis"] = zoomSource;
			}

			component.Screen( mesh, renderer, mesh.Bones.Select( b => model.Bones.AllBones[b].Name ).ToArray() );
			go.Enabled = true;
		}
		return true;
	}

	/// <summary>
	/// The mesh's faces as quads (the fourth corner completes the parallelogram), each mapping its corners into the canvas, in
	/// its bone's space on a one-bone skeleton named as the gun's bone. Borealis draws a model built in code from its buffers as
	/// they were when it first drew it, so the screen follows the gun by bone merge rather than by rewriting its vertices.
	/// </summary>
	void Screen( RuiMeshes.Mesh mesh, SkinnedModelRenderer gun, string[] bones )
	{
		_gun = gun;
		var size = _state.Asset.Size;
		// Painted at twice the RUI's canvas size (most are 256): a face often shows only part of the canvas, close to the eye.
		_target = Texture.CreateRenderTarget().WithSize( (int)(size.x * Supersample), (int)(size.y * Supersample) )
			.WithFormat( ImageFormat.RGBA16161616F ).Create( $"rui/{_state.Asset.Name}" );
		var material = Material.Create( $"rui_{_state.Asset.Name}_{Id}", "shaders/source1/r2_rui.shader" );
		// Set before Model.Builder bakes the mesh's SceneObject flags; standalone shader attributes do not populate them.
		material.Attributes.Set( "translucent", 1 );
		material.Attributes.Set( "DoNotCastShadows", 1 );
		material.Set( "g_tColor", _target );

		var vertices = new List<SourceModelBuilder.SkinnedVertex>();
		foreach ( var face in mesh.Faces )
		{
			var (a, b, c) = (mesh.Vertices[face.A], mesh.Vertices[face.B], mesh.Vertices[face.C]);
			var normal = Vector3.Cross( b - a, c - a ).Normal;
			var tangent = new Vector4( Vector3.Cross( normal, Vector3.Up ).Normal, -1 );
			var corners = new[] { a, b, c, FourthCorner( a, b, c, face.Uv ) };
			var pA = mesh.VertexParents[face.A];
			var cornerParents = new[] { pA, mesh.VertexParents[face.B], mesh.VertexParents[face.C], pA };
			foreach ( var i in (ReadOnlySpan<int>)[0, 1, 2, 0, 2, 3] )
				vertices.Add( new( corners[i], normal, tangent, face.Uv[i], new Color32( cornerParents[i], 0, 0, 0 ), new Color32( 255, 0, 0, 0 ) ) );
		}
		var built = new Mesh( material );
		built.CreateVertexBuffer( vertices.Count, vertices );
		// Borealis only draws indexed meshes.
		built.CreateIndexBuffer( vertices.Count, Enumerable.Range( 0, vertices.Count ).ToArray() );
		// A skinned model is culled by its bones' bounds: without them the bone's box is a point, often at the eye.
		var bounds = BBox.FromPoints( vertices.Select( v => v.position ) ).Grow( 1 );
		built.Bounds = bounds;
		var renderer = _renderer = AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.BoneMergeTarget = gun;
		var builder = Model.Builder;
		foreach ( var bone in bones )
			builder.AddBone( bone, Vector3.Zero, Rotation.Identity, bounds );
		renderer.Model = builder.AddMesh( built ).Create();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		MatchLayers();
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

	bool ShouldPaint()
	{
		if ( _state is null || _target is null || !_weapon.IsValid() || !_weapon.IsHeld || !_weapon.IsActive ) return false;
		if ( _weapon.Owner is { IsValid: true, ThirdPerson: true } ) return false;
		if ( _weapon is Firearm firearm )
		{
			if ( firearm.IsFullscreenScoped ) return false;
			if ( firearm.WeaponModel is WeaponViewModel vm && vm.IsHiddenForMantle ) return false;
		}
		return true;
	}

	protected override void OnUpdate()
	{
		MatchLayers();
		var visible = ShouldPaint() && _gun.IsValid() && _gun.SceneObject.IsValid() && _gun.SceneObject.RenderingEnabled;
		if ( _renderer.IsValid() && _renderer.SceneObject.IsValid() )
			_renderer.SceneObject.RenderingEnabled = visible;
		if ( !visible ) return;
		foreach ( var (arg, variable) in _args )
			_state.Arg( arg, Value( variable ) );
		_state.Time = (float)Time.NowDouble;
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
		"progress_ready_to_fire_frac" => (_weapon as Firearm)?.ReadyFraction ?? 1,
		"weapon_lifetime_shots" => (_weapon as Firearm)?.LifetimeShotsLeft ?? -1,
		"weapon_is_firing" => (_weapon as Firearm)?.Firing == true ? 1 : 0,
		"weapon_is_amped" => (_weapon as Firearm)?.ScriptData?.IsAmped == true ? 1 : 0,
		"weapon_latest_dryfire_time" => (_weapon as Firearm)?.LastDryFireTime ?? Firearm.NoDryFireTime,
		"weapon_is_incooldown" => (_weapon as Firearm)?.HeatVenting == true || (_weapon.PrimaryClipSize > 0 && _weapon.Clip1 <= 0) ? 1 : 0,
		"progress_weapon_charge_frac" or "player_chargefrac" => (_weapon as Firearm)?.ChargeFraction ?? 0,
		_ => float.TryParse( variable, NumberStyles.Float, CultureInfo.InvariantCulture, out var literal ) && float.IsFinite( literal ) ? literal : 0,
	};

	protected override void OnDestroy()
	{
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
	public readonly record struct Mesh( int[] Bones, Vector3[] Vertices, byte[] VertexParents, Face[] Faces );

	static readonly Dictionary<string, Dictionary<string, Mesh>> Cache = new( StringComparer.OrdinalIgnoreCase );

	public static Mesh? Find( SourceGameMount mount, string model, string name )
	{
		// Entries without faces or parent tables are from before they were read (a hotloaded session).
		if ( !Cache.TryGetValue( model, out var meshes ) || meshes.Values.Any( m => m.Faces is null || m.Bones is null || m.VertexParents is null ) ) Cache[model] = meshes = Read( mount, model );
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
				var (parentCount, vertexCount, faceCount) = (Math.Max( 1, I( record ) ), I( record + 4 ), I( record + 8 ));
				var (parents, vertices, map, uvs) = (record + I( record + 12 ), record + I( record + 16 ), record + I( record + 20 ), record + I( record + 24 ));
				var end = Array.IndexOf( b, (byte)0, record + 0x20 );
				var name = Encoding.ASCII.GetString( b, record + 0x20, end - (record + 0x20) );
				var bones = new int[parentCount];
				for ( var p = 0; p < parentCount; p++ ) bones[p] = S( parents + p * 2 );
				var points = new Vector3[vertexCount];
				var vertexParents = new byte[vertexCount];
				for ( var v = 0; v < vertexCount; v++ )
				{
					var slot = I( vertices + v * 16 );
					vertexParents[v] = (byte)Math.Clamp( slot, 0, parentCount - 1 );
					points[v] = new Vector3( F( vertices + v * 16 + 4 ), F( vertices + v * 16 + 8 ), F( vertices + v * 16 + 12 ) );
				}
				var faces = new Face[faceCount];
				for ( var f = 0; f < faceCount; f++ )
				{
					var uv = new Vector2[4];
					for ( var k = 0; k < 4; k++ ) uv[k] = new Vector2( F( uvs + f * 32 + k * 4 ), F( uvs + f * 32 + 16 + k * 4 ) );
					faces[f] = new Face( S( map + f * 6 ), S( map + f * 6 + 2 ), S( map + f * 6 + 4 ), uv );
				}
				meshes[name] = new Mesh( bones, points, vertexParents, faces );
			}
		}
		catch ( Exception e ) when ( e is ArgumentException or IndexOutOfRangeException )
		{
			Log.Trace( $"{model}: RUI meshes were not read: {e.Message}" );
		}
		return meshes;
	}
}
