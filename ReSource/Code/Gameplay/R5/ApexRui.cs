using System;

namespace Respawn.R5;

/// <summary>
/// Renders REAL Apex Legends 3D RUI surfaces (<c>ui</c> v43 layouts, <c>font</c> v12 SDF glyphs,
/// <c>uiia</c> v2 UI images, and RUI layout routines from <see cref="ApexRuiCode"/>)
/// directly onto the embedded RUI meshes of every Apex weapon and optic viewmodel, driven 100% by
/// each weapon's official <c>wepn</c> <c>UiData*</c> and active optic <c>Mod</c> overrides.
/// </summary>
[Hide]
public sealed class ApexGunScreen : Component
{
	private BaseCombatWeapon _weapon;
	private SkinnedModelRenderer _gun;
	private SkinnedModelRenderer _renderer;
	private Texture _target;
	private ApexRuiState _state;
	private ApexRuiVm _vm;
	private Action<ApexRuiVm> _code;
	private Dictionary<string, string> _args;
	private bool _isScopeAdsRui;
	private bool _isSheilaZoomScreen;
	private float _scopeShowFrac = 0.70f;
	private TimeSince _alive = 0;
	private TimeSince _sinceDraw;

	/// <summary>Destroys any previously attached 3D RUI child meshes on a viewmodel (called when swapping optics).</summary>
	internal static void Clear( ViewModel view )
	{
		if ( view?.Renderer is not { IsValid: true } renderer )
			return;
		foreach ( var child in renderer.GameObject.Children.Where( c => c.Name.StartsWith( "r5_rui_", StringComparison.OrdinalIgnoreCase ) ).ToList() )
			child.Destroy();
	}

	internal static bool Build( ViewModel view, BaseCombatWeapon weapon, Color accent, ApexAttachmentDef equippedOptic = null )
	{
		if ( view.Renderer is not { Model: { IsError: false } model } renderer )
			return false;

		Clear( view );

		var meshes = model.GetData<ApexRuiMeshSet>()?.Meshes;
		if ( meshes is null || meshes.Length == 0 )
			return true;

		var assets = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;
		var apex = weapon as ApexFirearm;
		var wepnData = assets is not null && !string.IsNullOrEmpty( apex?.ScriptName )
			? assets.WeaponData( apex.ScriptName )
			: null;

		var isSniperOptic = equippedOptic?.Reticle is ApexOpticReticle.Sniper6x or ApexOpticReticle.Sniper4x8x or ApexOpticReticle.DigiSniper4x10x
			|| (wepnData?.Number( "bodygroup_ads_scope_set", 0f ) ?? 0f) > 0f
			|| string.Equals( apex?.ScriptName, "mp_weapon_sniper", StringComparison.OrdinalIgnoreCase )
			|| string.Equals( apex?.ScriptName, "mp_ability_sniper_ult", StringComparison.OrdinalIgnoreCase );
		var opticMod = equippedOptic is not null ? wepnData?.Mod( equippedOptic ) : null;
		var scopeShowFrac = opticMod?.Number( "zoom_scope_frac_start", wepnData?.Number( "zoom_scope_frac_start", 0.70f ) ?? 0.70f )
			?? wepnData?.Number( "zoom_scope_frac_start", 0.70f ) ?? 0.70f;
		var spawnedAny = false;

		// Primary path: spawn EVERY enabled official Apex RUI from the weapon's WEPN UiData* + active optic Mod!
		if ( assets is not null && wepnData is not null )
		{
			foreach ( var entry in wepnData.GetActiveUiEntries( equippedOptic ) )
			{
				var rui = assets.GetRui( entry.Ui );
				var code = ApexRuiCode.Find( entry.Ui );
				if ( rui is null || code is null )
					continue;

				var isScopeRui = entry.Ui.Contains( "sniper", StringComparison.OrdinalIgnoreCase );
				var mesh = FindRuiMesh( meshes, model, entry.Mesh, skipScopeAds: !isScopeRui );
				if ( mesh is null )
					continue;

				SpawnRealRui( renderer, weapon, mesh.Value, rui, code, entry.Args, accent, isScopeRui, scopeShowFrac );
				spawnedAny = true;
			}
		}

		// Secondary path (e.g. weapons without WEPN UiData or mythic skins): match standard optic/ammo RUI directly.
		if ( !spawnedAny && assets is not null && !isSniperOptic && equippedOptic is { RuiMeshHints.Length: > 0 } )
		{
			var opticRuiName = equippedOptic.Reticle switch
			{
				ApexOpticReticle.Classic1x => "hcog_classic_sights",
				ApexOpticReticle.Bruiser2x => "hcog_upper",
				ApexOpticReticle.Holo1x => "holo_sights",
				ApexOpticReticle.VarHolo1x2x => "holo_variable_sights",
				ApexOpticReticle.DigiThreat1x => "cro_threat_sights",
				ApexOpticReticle.Ranger3x => "hcog_ranged_sights",
				ApexOpticReticle.Aog2x4x => "aog_variable_sights",
				_ => null,
			};
			if ( opticRuiName is not null && assets.GetRui( opticRuiName ) is { } rui && ApexRuiCode.Find( opticRuiName ) is { } code )
			{
				foreach ( var hint in equippedOptic.RuiMeshHints )
				{
					var hit = meshes.FirstOrDefault( m => m.Faces is { Length: > 0 } && m.Vertices is { Length: > 0 }
						&& model.Bones.GetBone( m.BoneName ) is not null
						&& !m.BoneName.Contains( "scope_ads", StringComparison.OrdinalIgnoreCase )
						&& m.Name.Contains( hint, StringComparison.OrdinalIgnoreCase ) );
					if ( hit.Faces is { Length: > 0 } )
					{
						var defaultArgs = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase )
						{
							["vis"] = "player_zoomfrac",
							["ammo"] = "weapon_ammo",
							["clipSize"] = "weapon_clipSize",
							["zoomFOV"] = "weapon_zoom_fov",
							["centerOffset"] = "weapon_ads_center_offset",
						};
						SpawnRealRui( renderer, weapon, hit, rui, code, defaultArgs, accent, false, scopeShowFrac );
						break;
					}
				}
			}
		}

		return true;
	}

	private static ApexRuiMeshData? FindRuiMesh( ApexRuiMeshData[] meshes, Model model, string targetMesh, bool skipScopeAds )
	{
		if ( string.IsNullOrEmpty( targetMesh ) ) return null;
		var norm = targetMesh.Replace( '\\', '/' );
		var leaf = Path.GetFileName( norm );
		// 1. Exact full path match
		foreach ( var m in meshes )
		{
			if ( m.Faces is not { Length: > 0 } || m.Vertices is not { Length: > 0 } ) continue;
			if ( model.Bones.GetBone( m.BoneName ) is null ) continue;
			if ( skipScopeAds && m.BoneName.Contains( "scope_ads", StringComparison.OrdinalIgnoreCase ) ) continue;
			var mn = m.Name.Replace( '\\', '/' );
			if ( mn.Equals( norm, StringComparison.OrdinalIgnoreCase ) )
				return m;
		}
		// 2. Leaf filename match (models/weapons/attachments/r101_rui_lower -> r101_rui_lower)
		foreach ( var m in meshes )
		{
			if ( m.Faces is not { Length: > 0 } || m.Vertices is not { Length: > 0 } ) continue;
			if ( model.Bones.GetBone( m.BoneName ) is null ) continue;
			if ( skipScopeAds && m.BoneName.Contains( "scope_ads", StringComparison.OrdinalIgnoreCase ) ) continue;
			var mn = m.Name.Replace( '\\', '/' );
			if ( mn.EndsWith( leaf, StringComparison.OrdinalIgnoreCase ) || Path.GetFileName( mn ).Equals( leaf, StringComparison.OrdinalIgnoreCase ) )
				return m;
		}
		return null;
	}

	private static void SpawnRealRui( SkinnedModelRenderer renderer, BaseCombatWeapon weapon, ApexRuiMeshData mesh, ApexRuiAsset rui, Action<ApexRuiVm> code, Dictionary<string, string> args, Color accent, bool isScopeAdsRui = false, float scopeShowFrac = 0.70f )
	{
		var go = new GameObject( renderer.GameObject, false, $"r5_rui_{rui.Name}_{mesh.Name}" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		var comp = go.AddComponent<ApexGunScreen>();
		comp._weapon = weapon;
		comp._state = new ApexRuiState( rui, args?.Keys );
		comp._vm = new ApexRuiVm();
		comp._code = code;
		comp._args = args ?? [];
		comp._isScopeAdsRui = isScopeAdsRui || mesh.BoneName.Contains( "scope_ads", StringComparison.OrdinalIgnoreCase );
		comp._isSheilaZoomScreen = rui.Name.Equals( "rampart_turret_screen", StringComparison.OrdinalIgnoreCase );
		comp._scopeShowFrac = scopeShowFrac;
		comp.CreateRealSurface( mesh, renderer );
		go.Enabled = true;
	}

	private void CreateRealSurface( ApexRuiMeshData mesh, SkinnedModelRenderer gun )
	{
		_gun = gun;
		// Render at ultra-crisp 2048x2048 supersampled resolution so close-up 1P weapon screens, optics, and sniper scopes stay razor-sharp!
		var rawW = Math.Max( 1, (int)_state.Asset.Size.x );
		var rawH = Math.Max( 1, (int)_state.Asset.Size.y );
		var maxDim = Math.Max( rawW, rawH );
		var supersample = maxDim <= 256 ? 8 : (maxDim <= 512 ? 4 : (maxDim <= 1024 ? 2 : 1));
		var rtW = Math.Clamp( rawW * supersample, 1024, 2048 );
		var rtH = Math.Clamp( rawH * supersample, 1024, 2048 );
		if ( rawW != rawH && (rtW == 2048 || rtH == 2048) )
		{
			var aspect = rawW / (float)rawH;
			if ( aspect > 1f ) { rtW = 2048; rtH = Math.Max( 512, (int)MathF.Round( 2048f / aspect ) ); }
			else { rtH = 2048; rtW = Math.Max( 512, (int)MathF.Round( 2048f * aspect ) ); }
		}

		_target = Texture.CreateRenderTarget()
			.WithSize( rtW, rtH )
			.WithFormat( ImageFormat.RGBA16161616F )
			.Create( $"r5_rui/{_state.Asset.Name}_{Id}" );

		var material = Material.Create( $"r5_rui_{_state.Asset.Name}_{Id}", "shaders/respawn/r5_rui.shader" );
		material.Set( "g_tColor", _target );

		// Real Apex RUI meshes store exact 0..1 canvas UVs per face, with faces >= FirstMirrored using mirrored winding.
		var vertices = new List<SourceModelBuilder.SkinnedVertex>();
		for ( var f = 0; f < mesh.Faces.Length; f++ )
		{
			var face = mesh.Faces[f];
			if ( face.A < 0 || face.A >= mesh.Vertices.Length || face.B < 0 || face.B >= mesh.Vertices.Length || face.C < 0 || face.C >= mesh.Vertices.Length )
				continue;
			var a = mesh.Vertices[face.A];
			var b = mesh.Vertices[face.B];
			var c = mesh.Vertices[face.C];
			var mirrored = f >= mesh.FirstMirrored;
			var normal = Vector3.Cross( b - a, c - a ).Normal;
			if ( mirrored )
				normal = -normal;
			var bias = normal * 0.018f;
			a += bias; b += bias; c += bias;
			var tangent = new Vector4( Vector3.Cross( normal, Vector3.Up ).Normal, -1f );
			var isTri = (face.UVs[3] - face.UVs[2]).LengthSquared < 1e-8f;
			var corners = isTri
				? new[] { a, b, c }
				: new[] { a, b, c, FourthCorner( a, b, c, face.UVs ) };
			ReadOnlySpan<int> indices = isTri
				? (mirrored ? [0, 2, 1] : [0, 1, 2])
				: (mirrored ? [0, 2, 1, 0, 3, 2] : [0, 1, 2, 0, 2, 3]);
			foreach ( var idx in indices )
				vertices.Add( new( corners[idx], normal, tangent, face.UVs[idx], new Color32( 0, 0, 0, 0 ), new Color32( 255, 0, 0, 0 ) ) );
		}

		if ( vertices.Count == 0 )
			return;

		var built = new Mesh( material );
		built.CreateVertexBuffer( vertices.Count, vertices );
		built.CreateIndexBuffer( vertices.Count, Enumerable.Range( 0, vertices.Count ).ToArray() );
		var bounds = BBox.FromPoints( vertices.Select( v => v.position ) ).Grow( 1f );
		built.Bounds = bounds;

		var renderer = _renderer = AddComponent<SkinnedModelRenderer>();
		renderer.UseAnimGraph = false;
		renderer.BoneMergeTarget = gun;
		renderer.Model = Model.Builder.AddBone( mesh.BoneName, Vector3.Zero, Rotation.Identity, bounds ).AddMesh( built ).Create();
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		MatchLayers();
	}

	private static Vector3 FourthCorner( Vector3 a, Vector3 b, Vector3 c, Vector2[] uv )
	{
		var du1 = uv[1] - uv[0];
		var du2 = uv[2] - uv[0];
		var det = du1.x * du2.y - du1.y * du2.x;
		if ( MathF.Abs( det ) < 1e-6f ) return a + c - b;
		var u = ((b - a) * du2.y - (c - a) * du1.y) / det;
		var v = ((c - a) * du1.x - (b - a) * du2.x) / det;
		var d = uv[3] - uv[0];
		return a + u * d.x + v * d.y;
	}

	private void MatchLayers()
	{
		if ( !_renderer.IsValid() || !_gun.IsValid() ) return;
		if ( _renderer.RenderOptions.Game != _gun.RenderOptions.Game ) _renderer.RenderOptions.Game = _gun.RenderOptions.Game;
		if ( _renderer.RenderOptions.Overlay != _gun.RenderOptions.Overlay ) _renderer.RenderOptions.Overlay = _gun.RenderOptions.Overlay;
	}

	protected override void OnUpdate()
	{
		MatchLayers();
		if ( _state is null || _vm is null || _code is null || _target is null || !_weapon.IsValid() )
			return;

		// Throttle non-ADS updates slightly (~30 Hz), run 60+ Hz while ADS or firing for silky smooth reticles & bars.
		var apex = _weapon as ApexFirearm;
		var ads = apex?.Aim ?? 0f;
		var sniperScoped = apex?.WeaponModel is ApexViewModel avm && avm.IsSniperScopeActive;
		if ( _renderer.IsValid() )
		{
			var visible = _isScopeAdsRui ? (ads >= _scopeShowFrac)
				: _isSheilaZoomScreen ? (apex is not null && apex.ZoomToggleFrac > 0.08f)
				: !sniperScoped;
			if ( _renderer.Enabled != visible )
				_renderer.Enabled = visible;
			if ( !visible )
				return;
		}
		var minInterval = ads > 0.05f ? 0.016f : 0.033f;
		if ( _sinceDraw < minInterval )
			return;
		_sinceDraw = 0;

		foreach ( var (argName, clientVar) in _args )
		{
			if ( clientVar.Equals( "weapon_ads_center_offset", StringComparison.OrdinalIgnoreCase ) )
				_state.ArgVec2( argName, Vector2.Zero );
			else if ( clientVar.Equals( "player_eye_angles", StringComparison.OrdinalIgnoreCase ) )
			{
				var ang = _weapon.Owner?.EyeAngles ?? Scene?.Camera?.WorldRotation.Angles() ?? Angles.Zero;
				// Normalize yaw into (-180, 180] so RUI compass curves map cleanly to (0, 1] without wrapping ambiguity.
				var yaw = ((ang.yaw % 360f) + 540f) % 360f - 180f;
				if ( yaw <= -179.99f ) yaw = 180f;
				var pitch = Math.Clamp( ((ang.pitch % 360f) + 540f) % 360f - 180f, -89f, 89f );
				_state.ArgVec3( argName, new Vector3( pitch, yaw, ang.roll ) );
			}
			else if ( clientVar.Equals( "variable_sights_offsets", StringComparison.OrdinalIgnoreCase ) )
			{
				// Normalized 200m / 300m / 400m / 500m bullet-drop stadia offsets for 3x/2x-4x/sniper RUI scopes.
				_state.ArgVec4( argName, new Vector4( 0.08f, 0.16f, 0.25f, 0.36f ) );
			}
			else
				_state.Arg( argName, ResolveClientVar( clientVar, apex ) );
		}

		_state.Time = _alive;
		_state.AdsFrac = _isScopeAdsRui ? MathF.Max( ads, 1f ) : ads;
		_vm.Reset( _state );
		_code( _vm );

		using var painter = Painter.Begin( _target );
		painter.Clear( Color.Transparent );
		ApexRuiRenderer.Draw( painter, _state, new Rect( 0, 0, _target.Width, _target.Height ), linear: true );
	}

	private float ResolveClientVar( string variable, ApexFirearm apex )
	{
		var clipSize = Math.Max( _weapon.PrimaryClipSize, 1 );
		return variable.ToLowerInvariant() switch
		{
			"weapon_ammo" => _weapon.Clip1,
			"weapon_clipsize" or "eweaponvar.ammo_clip_size" => clipSize,
			"weapon_ammofrac" or "progress_weapon_clip_ammo_frac" => _weapon.Clip1 / (float)clipSize,
			"weapon_ammoclipcount" or "weapon_stockpileclipcount" or "weapon_clipcount" => Math.Clamp( _weapon.Ammo1 / clipSize, 0, 99 ),
			"weapon_ammopool" => _weapon.Ammo1,
			"player_zoomfrac" => _isSheilaZoomScreen ? (apex?.ZoomToggleFrac ?? 0f) : (apex?.Aim ?? 0f),
			"player_chargefrac" or "player_chargefrac_curved" or "weapon_script_float_0" => apex?.ChargeFraction ?? 0f,
			"weapon_zoom_fov" => apex?.EffectiveZoomFov ?? 70f,
			"weapon_is_reloading" => _weapon.IsReloading ? 1f : 0f,
			"weapon_is_active" => _weapon.IsActive ? 1f : 0f,
			"weapon_is_firing" => Input.Down( "attack1" ) && _weapon.Clip1 > 0 && !_weapon.IsReloading ? 1f : 0f,
			"weapon_is_incooldown" => _weapon.Clip1 <= 0 ? 1f : 0f,
			"weapon_is_amped" => 0f,
			"weapon_lifetime_shots" => -1f,
			"weapon_last_primary_attack_time" => MathF.Max( 0f, _alive - (apex?.SinceLastShot ?? 10f) ),
			"weapon_spread" => apex?.Ballistics.SpreadBase.x ?? 0.02f,
			"weapon_sniper_range_dot_distance" => 100f,
			"distance_to_crosshair_target" => TraceCrosshairDistance(),
			"player_cloaked" => 0f,
			"eweaponvar.ammo_per_shot" => 1f,
			"eweaponvar.bolt_zero_distance" => 100f,
			"eweaponvar.burst_fire_count" => apex is { UsesBurstFire: true, Burst: { } b } ? b.Rounds : 1f,
			"eweaponvar.is_semi_auto" => apex is not null && !apex.PrimaryAutomatic && !apex.UsesBurstFire ? 1f : 0f,
			"eweaponvar.fire_mode" => apex is { IsAltFireMode: true } ? 1f : 0f,
			_ => 0f,
		};
	}

	private float TraceCrosshairDistance()
	{
		if ( Scene is not { Camera: { IsValid: true } cam } ) return 3937f;
		var tr = Scene.Trace.Ray( cam.WorldPosition, cam.WorldPosition + cam.WorldRotation.Forward * 39370f )
			.IgnoreGameObjectHierarchy( _weapon?.Owner?.GameObject )
			.Run();
		return tr.Hit ? tr.Distance : 39370f;
	}

	/// <summary>
	/// Renders any real Apex Legends RUI asset (<c>ui</c> v43 + <c>font</c> v12 + <c>uiia</c> v2 + lifted <c>ApexRuiCode</c>)
	/// directly onto a target texture — usable for HUD overlays, live previews, and automated verification.
	/// </summary>
	public static bool RenderPreview( Texture target, string ruiName, Dictionary<string, float> args = null, float time = 1f, bool linear = false )
	{
		if ( target is null || string.IsNullOrEmpty( ruiName ) ) return false;
		var assets = (Sandbox.Mounting.Directory.Get( "r5" ) as ApexMount)?.Assets;
		var rui = assets?.GetRui( ruiName );
		var code = ApexRuiCode.Find( ruiName );
		if ( rui is null || code is null ) return false;

		var argNames = args?.Keys.Append( "centerOffset" ) ?? ["centerOffset"];
		var state = new ApexRuiState( rui, argNames );
		if ( args is not null )
		{
			foreach ( var (k, v) in args )
				state.Arg( k, v );
		}
		state.ArgVec2( "centerOffset", Vector2.Zero );
		state.Time = time;
		state.AdsFrac = args?.GetValueOrDefault( "vis", 1f ) ?? 1f;

		var vm = new ApexRuiVm();
		vm.Reset( state );
		code( vm );

		using var painter = Painter.Begin( target );
		painter.Clear( Color.Transparent );
		ApexRuiRenderer.Draw( painter, state, new Rect( 0, 0, target.Width, target.Height ), linear: linear );
		return true;
	}

	protected override void OnDestroy()
	{
		_target?.Dispose();
		_target = null;
	}
}

public enum ApexCrosshairStyle
{
	Assault,
	Smg,
	Lmg,
	ShotgunBox,
	Peacekeeper,
	Mastiff,
	Mozambique,
	TripleTake,
	Sniper,
	Bow,
	LStar,
	Pistol,
	DotOnly,
}

/// <summary>Draws Apex Legends' centered HUD crosshairs, ADS optic reticles, Digital Threat thermal boxes, choke/heat indicators, and colored hitmarkers.</summary>
internal static class ApexCrosshair
{
	public static readonly Color Neutral = Color.FromBytes( 250, 250, 250 );
	public static readonly Color Ally = Color.FromBytes( 87, 151, 219 );
	public static readonly Color Enemy = Color.FromBytes( 225, 10, 10 );

	public static float AdjustedSpread( float degrees, CameraComponent camera )
	{
		var tangent = MathF.Tan( (camera.FieldOfView * 0.5f).DegreeToRadian() );
		var vertical = camera.FovAxis == CameraComponent.Axis.Horizontal ? tangent * Screen.Height / Screen.Width : tangent;
		return MathF.Tan( degrees.DegreeToRadian() ) / Math.Min( vertical * 4f / 3f, 1f );
	}

	public static Color TeamColor( Scene scene, Ray view, GameObject owner, float enemyRange )
	{
		var tr = scene.Trace.Ray( view, 32768f ).IgnoreGameObjectHierarchy( owner ).WithoutTags( "trigger", "ragdoll" ).Run();
		if ( !tr.Hit || tr.GameObject?.Components.GetInAncestorsOrSelf<Sandbox.Npcs.BaseNpc>() is not { } npc || npc.Health <= 0 )
			return Neutral;
		return npc.GetDisposition( owner ) switch
		{
			Sandbox.Npcs.Disposition.Friendly => Ally,
			Sandbox.Npcs.Disposition.Hostile or Sandbox.Npcs.Disposition.Fearful when tr.Distance < enemyRange => Enemy,
			_ => Neutral,
		};
	}

	public static void Draw( Painter painter, Vector2 center, ApexCrosshairStyle style,
		float spreadPx, float ads, float charge, bool sprinting, bool reloading, Color team, float hitmarkerAlpha,
		ApexOpticReticle equippedOptic = ApexOpticReticle.None, bool altZoom = false,
		Color? hitmarkerColor = null, Scene scene = null, CameraComponent camera = null, GameObject owner = null )
	{
		var scale = MathF.Max( 0.5f, Screen.Height / 1080f );
		var alpha = Math.Clamp( 0.88f - ads * 1.15f - (sprinting || reloading ? 0.55f : 0f), 0f, 0.92f );
		var s = Math.Clamp( spreadPx, 6f, 110f ) * scale;
		var col = team.WithAlpha( alpha );
		var outline = Color.Black.WithAlpha( alpha * 0.85f );

		if ( alpha > 0.01f )
		{
			var t = MathF.Max( 2f, 2.5f * scale );
			var len = 14f * scale;

			switch ( style )
			{
				case ApexCrosshairStyle.Assault:
				case ApexCrosshairStyle.Lmg:
				case ApexCrosshairStyle.Pistol:
					Dot( painter, center.x, center.y, 2.2f * scale, col, outline );
					Bar( painter, center.x - t * 0.5f, center.y - s - len, t, len, col, outline );
					Bar( painter, center.x - t * 0.5f, center.y + s, t, len, col, outline );
					Bar( painter, center.x - s - len, center.y - t * 0.5f, len, t, col, outline );
					Bar( painter, center.x + s, center.y - t * 0.5f, len, t, col, outline );
					break;

				case ApexCrosshairStyle.Smg:
					Dot( painter, center.x, center.y, 2f * scale, col, outline );
					len = 10f * scale;
					Bar( painter, center.x - t * 0.5f, center.y - s - len, t, len, col, outline );
					Bar( painter, center.x - s - len, center.y - t * 0.5f, len, t, col, outline );
					Bar( painter, center.x + s, center.y - t * 0.5f, len, t, col, outline );
					break;

				case ApexCrosshairStyle.Mastiff:
				{
					var fan = MathX.Lerp( 46f, 22f, ads ) * scale;
					Dot( painter, center.x, center.y, 2.2f * scale, col, outline );
					Bar( painter, center.x - fan, center.y - 6f * scale, t, 12f * scale, col, outline );
					Bar( painter, center.x + fan - t, center.y - 6f * scale, t, 12f * scale, col, outline );
					Bar( painter, center.x - fan, center.y - 6f * scale, 10f * scale, t, col, outline );
					Bar( painter, center.x + fan - 10f * scale, center.y - 6f * scale, 10f * scale, t, col, outline );
					Bar( painter, center.x - fan, center.y + 6f * scale - t, 10f * scale, t, col, outline );
					Bar( painter, center.x + fan - 10f * scale, center.y + 6f * scale - t, 10f * scale, t, col, outline );
					break;
				}

				case ApexCrosshairStyle.Mozambique:
				{
					var r = 2.6f * scale;
					var spread = MathX.Lerp( 18f, 8f, ads ) * scale;
					Dot( painter, center.x, center.y - spread * 0.6f, r, col, outline );
					Dot( painter, center.x - spread, center.y + spread * 0.6f, r, col, outline );
					Dot( painter, center.x + spread, center.y + spread * 0.6f, r, col, outline );
					break;
				}

				case ApexCrosshairStyle.Peacekeeper:
				case ApexCrosshairStyle.ShotgunBox:
				{
					var box = MathX.Lerp( Math.Max( s, 26f * scale ), 10f * scale, charge );
					var cLen = 10f * scale;
					var cCol = charge > 0.1f ? Color.Lerp( col, new Color( 0.35f, 0.85f, 1f, alpha ), charge ) : col;
					Bar( painter, center.x - box, center.y - box, cLen, t, cCol, outline );
					Bar( painter, center.x - box, center.y - box, t, cLen, cCol, outline );
					Bar( painter, center.x + box - cLen, center.y - box, cLen, t, cCol, outline );
					Bar( painter, center.x + box - t, center.y - box, t, cLen, cCol, outline );
					Bar( painter, center.x - box, center.y + box - t, cLen, t, cCol, outline );
					Bar( painter, center.x - box, center.y + box - cLen, t, cLen, cCol, outline );
					Bar( painter, center.x + box - cLen, center.y + box - t, cLen, t, cCol, outline );
					Bar( painter, center.x + box - t, center.y + box - cLen, t, cLen, cCol, outline );
					Dot( painter, center.x, center.y, 2f * scale, cCol, outline );
					break;
				}

				case ApexCrosshairStyle.TripleTake:
				{
					var sep = MathX.Lerp( 28f * scale, 2f * scale, charge );
					var cCol = charge > 0.1f ? Color.Lerp( col, new Color( 0.35f, 0.85f, 1f, alpha ), charge ) : col;
					Dot( painter, center.x, center.y, 2.2f * scale, cCol, outline );
					Dot( painter, center.x - sep, center.y, 2.2f * scale, cCol, outline );
					Dot( painter, center.x + sep, center.y, 2.2f * scale, cCol, outline );
					break;
				}

				case ApexCrosshairStyle.Bow:
				{
					var spread = MathX.Lerp( 32f, 8f, charge ) * scale;
					var bCol = Color.Lerp( col, new Color( 1f, 0.85f, 0.25f, alpha ), charge );
					Dot( painter, center.x, center.y, 2.4f * scale, bCol, outline );
					Bar( painter, center.x - spread - 12f * scale, center.y - t * 0.5f, 12f * scale, t, bCol, outline );
					Bar( painter, center.x + spread, center.y - t * 0.5f, 12f * scale, t, bCol, outline );
					Bar( painter, center.x - t * 0.5f, center.y + spread, t, 10f * scale, bCol, outline );
					break;
				}

				case ApexCrosshairStyle.LStar:
				{
					var hCol = Color.Lerp( col, new Color( 1f, 0.2f, 0.1f, alpha ), charge );
					Dot( painter, center.x, center.y, 2.4f * scale, hCol, outline );
					Bar( painter, center.x - s - 10f * scale, center.y - 6f * scale, t, 12f * scale, hCol, outline );
					Bar( painter, center.x + s + 10f * scale - t, center.y - 6f * scale, t, 12f * scale, hCol, outline );
					var barW = 54f * scale;
					Bar( painter, center.x - barW * 0.5f, center.y + 26f * scale, barW, 4f * scale, Color.Black.WithAlpha( alpha * 0.6f ), Color.Transparent );
					if ( charge > 0.01f )
						Bar( painter, center.x - barW * 0.5f, center.y + 26f * scale, barW * charge, 4f * scale, hCol, Color.Transparent );
					break;
				}

				case ApexCrosshairStyle.Sniper:
				case ApexCrosshairStyle.DotOnly:
					Dot( painter, center.x, center.y, 2.2f * scale, col, outline );
					break;
			}
		}

		// Digital Threat thermal enemy highlight when ADS with 1x Digital Threat or 4x-10x Digital Sniper Threat.
		if ( ads > 0.65f && scene.IsValid() && camera.IsValid()
			&& equippedOptic is ApexOpticReticle.DigiThreat1x or ApexOpticReticle.DigiSniper4x10x )
		{
			var maxRange = equippedOptic == ApexOpticReticle.DigiSniper4x10x ? 6000f : 1800f;
			var coneR = (equippedOptic == ApexOpticReticle.DigiSniper4x10x ? 0.36f : 0.24f) * MathF.Min( Screen.Width, Screen.Height );
			var ta = Math.Clamp( (ads - 0.65f) / 0.25f, 0f, 1f );
			foreach ( var npc in scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
			{
				if ( !npc.IsValid() || npc.GameObject == owner ) continue;
				var pos = npc.WorldPosition + Vector3.Up * 38f;
				if ( pos.Distance( camera.WorldPosition ) > maxRange ) continue;
				var sp = camera.PointToScreenPixels( pos, out var behind );
				if ( behind || sp.Distance( center ) > coneR ) continue;
				var top = camera.PointToScreenPixels( npc.WorldPosition + Vector3.Up * 70f );
				var bot = camera.PointToScreenPixels( npc.WorldPosition + Vector3.Up * 4f );
				var bh = Math.Clamp( MathF.Abs( bot.y - top.y ), 18f, 220f );
				var bw = bh * 0.48f;
				var rect = new Rect( sp.x - bw * 0.5f, sp.y - bh * 0.5f, bw, bh );
				painter.Fill = Fill.Solid( new Color( 1f, 0.12f, 0.08f, ta * 0.24f ) );
				painter.Stroke = new Stroke( new Color( 1f, 0.22f, 0.12f, ta * 0.92f ), 2f * scale );
				painter.Rect( rect );
			}
		}

		// All ADS reticles (1x–4x optics, sniper scopes, and iron sights) render exclusively via their real 3D Apex RUI surfaces!

		if ( hitmarkerAlpha > 0.01f )
		{
			var hmCol = (hitmarkerColor ?? new Color( 1f, 0.25f, 0.2f )).WithAlpha( hitmarkerAlpha );
			var hmOut = Color.Black.WithAlpha( hitmarkerAlpha * 0.7f );
			var d0 = 7f * scale;
			var d1 = 16f * scale;
			painter.Stroke = new Stroke( hmOut, 4f * scale );
			painter.Line( center + new Vector2( -d1, -d1 ), center + new Vector2( -d0, -d0 ) );
			painter.Line( center + new Vector2( d1, -d1 ), center + new Vector2( d0, -d0 ) );
			painter.Line( center + new Vector2( -d1, d1 ), center + new Vector2( -d0, d0 ) );
			painter.Line( center + new Vector2( d1, d1 ), center + new Vector2( d0, d0 ) );
			painter.Stroke = new Stroke( hmCol, 2f * scale );
			painter.Line( center + new Vector2( -d1, -d1 ), center + new Vector2( -d0, -d0 ) );
			painter.Line( center + new Vector2( d1, -d1 ), center + new Vector2( d0, -d0 ) );
			painter.Line( center + new Vector2( -d1, d1 ), center + new Vector2( -d0, d0 ) );
			painter.Line( center + new Vector2( d1, d1 ), center + new Vector2( d0, d0 ) );
		}
	}

	private static void Bar( Painter painter, float x, float y, float w, float h, Color c, Color o )
	{
		if ( c.a <= 0.01f ) return;
		painter.Stroke = Stroke.None;
		painter.Fill = Fill.Solid( o );
		painter.Rect( new Rect( x - 1, y - 1, w + 2, h + 2 ) );
		painter.Fill = Fill.Solid( c );
		painter.Rect( new Rect( x, y, w, h ) );
	}

	private static void Dot( Painter painter, float cx, float cy, float r, Color c, Color o )
	{
		if ( c.a <= 0.01f ) return;
		painter.Stroke = Stroke.None;
		painter.Fill = Fill.Solid( o );
		painter.Circle( new Vector2( cx, cy ), r + 1.2f );
		painter.Fill = Fill.Solid( c );
		painter.Circle( new Vector2( cx, cy ), r );
	}
}

