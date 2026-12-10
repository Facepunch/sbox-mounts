using System;
using System.Collections.Generic;

namespace SithEngine;

/// <summary>
/// Authentic OpenJKDF2 rdPolyline lightsaber blade renderer.
/// Draws 3 camera-facing quads (tapered 32x256 shaft + 32x32 tip & base caps) with
/// jkSaber_PolylineRand vertical UV shimmer, shared by both SithLightsaber (FP POV + TP) and SithDarkJedi.
/// </summary>
[Hide]
public sealed class SithSaberBladeRenderer : Component
{
	[Property] public SithSaberColor BladeColor { get; set; } = SithSaberColor.Green;
	[Property] public float BladeLength { get; set; } = 48f; // 0.12 JKU * 400
	[Property] public float BaseRadius { get; set; } = 1.28f; // 0.0032 JKU * 400
	[Property] public float TipRadius { get; set; } = 0.72f; // 0.0018 JKU * 400
	[Property] public bool OverlayMode { get; set; }

	private Material _sideMat;
	private Material _tipMat;
	private SithSaberColor _appliedColor;
	private bool _hasColor;
	private bool _materialsOverlay;

	private GameObject _shaftGo;
	private GameObject _baseCapGo;
	private GameObject _tipCapGo;
	private ModelRenderer _shaftRenderer;
	private ModelRenderer _baseCapRenderer;
	private ModelRenderer _tipCapRenderer;

	private static Model _unitQuadModel;
	private static Model _taperedShaftModel;
	private float _uvScrollV;
	private int _tickCount;

	public void UpdateBlade( Vector3 baseWorldPos, Vector3 axisWorldDir, float extend, SithSaberColor color, float widthScale = 1f, bool visible = true )
	{
		if ( !visible || extend <= 0.01f || Application.IsDedicatedServer )
		{
			SetVisible( false );
			return;
		}

		EnsureRenderers();
		EnsureMaterials( color );

		var cam = Scene?.Camera;
		if ( !cam.IsValid() || !_shaftGo.IsValid() || !_baseCapGo.IsValid() || !_tipCapGo.IsValid() )
		{
			SetVisible( false );
			return;
		}

		var axis = axisWorldDir.LengthSquared > 1e-6f ? axisWorldDir.Normal : Vector3.Forward;
		float len = MathF.Max( 1f, BladeLength * extend );
		var tipWorldPos = baseWorldPos + axis * len;
		var midWorldPos = (baseWorldPos + tipWorldPos) * 0.5f;

		// jkSaber_PolylineRand: scroll V every frame, reset every 16 ticks for iconic hum shimmer.
		_tickCount++;
		if ( (_tickCount & 0xF) == 0 )
			_uvScrollV = 0f;
		else
			_uvScrollV += (Game.Random.Float( 0f, 1f ) - 0.8f) * (80f / 256f);

		_sideMat?.Attributes.Set( "UvScrollV", _uvScrollV );

		var camPos = cam.WorldPosition;
		var viewToMid = (midWorldPos - camPos);
		var viewDir = viewToMid.LengthSquared > 1e-6f ? viewToMid.Normal : cam.WorldRotation.Forward;

		// Camera-facing axial billboard for the blade shaft (rdPolyline_Draw).
		var perp = Vector3.Cross( viewDir, axis );
		if ( perp.LengthSquared <= 1e-6f )
			perp = cam.WorldRotation.Right;
		else
			perp = perp.Normal;

		var faceNormal = Vector3.Cross( axis, perp ).Normal;
		var shaftRot = Rotation.LookAt( faceNormal, axis );

		float bRad = BaseRadius * widthScale;
		float tRad = TipRadius * widthScale;

		_shaftGo.WorldPosition = midWorldPos;
		_shaftGo.WorldRotation = shaftRot;
		_shaftGo.WorldScale = new Vector3( 1f, bRad * 2f, len );

		// Camera-facing circular base & tip caps nudged slightly behind along view ray to prevent Z-fighting.
		var capRot = Rotation.LookAt( -viewDir, cam.WorldRotation.Up );
		_baseCapGo.WorldPosition = baseWorldPos + viewDir * 0.35f;
		_baseCapGo.WorldRotation = capRot;
		_baseCapGo.WorldScale = new Vector3( 1f, bRad * 2f, bRad * 2f );

		_tipCapGo.WorldPosition = tipWorldPos + viewDir * 0.35f;
		_tipCapGo.WorldRotation = capRot;
		_tipCapGo.WorldScale = new Vector3( 1f, tRad * 2f, tRad * 2f );

		SetVisible( true );
	}

	public void SetVisible( bool visible )
	{
		if ( _shaftRenderer.IsValid() ) _shaftRenderer.Enabled = visible;
		if ( _baseCapRenderer.IsValid() ) _baseCapRenderer.Enabled = visible;
		if ( _tipCapRenderer.IsValid() ) _tipCapRenderer.Enabled = visible;
	}

	private void EnsureRenderers()
	{
		if ( _shaftGo.IsValid() && _baseCapGo.IsValid() && _tipCapGo.IsValid() )
			return;

		var quad = GetOrBuildUnitQuad();
		var shaftQuad = GetOrBuildTaperedShaftQuad();
		_shaftGo = CreateQuadChild( "SaberShaft", shaftQuad, out _shaftRenderer );
		_baseCapGo = CreateQuadChild( "SaberBaseCap", quad, out _baseCapRenderer );
		_tipCapGo = CreateQuadChild( "SaberTipCap", quad, out _tipCapRenderer );
	}

	private GameObject CreateQuadChild( string name, Model quad, out ModelRenderer renderer )
	{
		var go = new GameObject( GameObject, true, name ) { NetworkMode = NetworkMode.Never };
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Absolute;
		renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = quad;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.RenderOptions.Game = !OverlayMode;
		renderer.RenderOptions.Overlay = OverlayMode;
		return go;
	}

	private void EnsureMaterials( SithSaberColor color )
	{
		if ( _hasColor && _appliedColor == color && _materialsOverlay == OverlayMode && _sideMat is not null && _tipMat is not null )
			return;

		_appliedColor = color;
		_hasColor = true;
		_materialsOverlay = OverlayMode;

		var mount = Sandbox.Mounting.Directory.Get( "jkdf2" ) as SithMount;
		var cards = SithSaberBladeCardGenerator.GetOrCreateForColor( mount, color );

		_sideMat = Material.Create( $"sith_saber_side_{color}_{(OverlayMode ? "ov" : "w")}", "shaders/sith_saber.shader" );
		_sideMat.Set( "Color", cards.SideTexture );
		_sideMat.SetFeature( "F_TIP_CUTOUT", 0 );
		_sideMat.SetFeature( "F_NO_DEPTH_WRITE", OverlayMode ? 1 : 0 );
		_sideMat.Attributes.Set( "EmissionBoost", 1.45f );

		_tipMat = Material.Create( $"sith_saber_tip_{color}_{(OverlayMode ? "ov" : "w")}", "shaders/sith_saber.shader" );
		_tipMat.Set( "Color", cards.TipTexture );
		_tipMat.SetFeature( "F_TIP_CUTOUT", 1 );
		_tipMat.SetFeature( "F_NO_DEPTH_WRITE", 1 );
		_tipMat.Attributes.Set( "EmissionBoost", 1.45f );

		if ( _shaftRenderer.IsValid() ) _shaftRenderer.MaterialOverride = _sideMat;
		if ( _baseCapRenderer.IsValid() ) _baseCapRenderer.MaterialOverride = _tipMat;
		if ( _tipCapRenderer.IsValid() ) _tipCapRenderer.MaterialOverride = _tipMat;
	}

	protected override void OnDestroy()
	{
		_shaftGo?.Destroy();
		_baseCapGo?.Destroy();
		_tipCapGo?.Destroy();
		base.OnDestroy();
	}

	private static Model GetOrBuildUnitQuad()
	{
		if ( _unitQuadModel is not null && !_unitQuadModel.IsError )
			return _unitQuadModel;

		// Unit quad in YZ plane facing +X: width along Y [-0.5..0.5], height along Z [-0.5..0.5].
		var n = Vector3.Forward;
		var t = Vector3.Right;
		var verts = new List<Vertex>( 4 )
		{
			new( new Vector3( 0f, -0.5f, -0.5f ), n, t, new Vector4( 0f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f,  0.5f, -0.5f ), n, t, new Vector4( 1f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f,  0.5f,  0.5f ), n, t, new Vector4( 1f, 0f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, -0.5f,  0.5f ), n, t, new Vector4( 0f, 0f, 0f, 0f ) ) { Color = Color32.White },
		};
		var indices = new List<int>( 6 ) { 0, 1, 2, 0, 2, 3 };

		var mesh = new Mesh( Material.Load( "materials/default.vmat" ) );
		mesh.Bounds = new BBox( new Vector3( -0.1f, -0.5f, -0.5f ), new Vector3( 0.1f, 0.5f, 0.5f ) );
		mesh.CreateVertexBuffer( verts.Count, verts );
		mesh.CreateIndexBuffer( indices.Count, indices );
		return _unitQuadModel = Model.Builder.AddMesh( mesh ).Create();
	}

	private static Model GetOrBuildTaperedShaftQuad()
	{
		if ( _taperedShaftModel is not null && !_taperedShaftModel.IsError )
			return _taperedShaftModel;

		// Tapered quad matching JKDF2 rdPolyline_Draw: base half-width 0.5 at z=-0.5, tip half-width 0.5 * (0.0018/0.0032) = 0.28125 at z=+0.5.
		const float tipHalf = 0.28125f;
		var n = Vector3.Forward;
		var t = Vector3.Right;
		var verts = new List<Vertex>( 4 )
		{
			new( new Vector3( 0f, -0.5f, -0.5f ), n, t, new Vector4( 0f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f,  0.5f, -0.5f ), n, t, new Vector4( 1f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f,  tipHalf,  0.5f ), n, t, new Vector4( 1f, 0f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, -tipHalf,  0.5f ), n, t, new Vector4( 0f, 0f, 0f, 0f ) ) { Color = Color32.White },
		};
		var indices = new List<int>( 6 ) { 0, 1, 2, 0, 2, 3 };

		var mesh = new Mesh( Material.Load( "materials/default.vmat" ) );
		mesh.Bounds = new BBox( new Vector3( -0.1f, -0.5f, -0.5f ), new Vector3( 0.1f, 0.5f, 0.5f ) );
		mesh.CreateVertexBuffer( verts.Count, verts );
		mesh.CreateIndexBuffer( indices.Count, indices );
		return _taperedShaftModel = Model.Builder.AddMesh( mesh ).Create();
	}
}
