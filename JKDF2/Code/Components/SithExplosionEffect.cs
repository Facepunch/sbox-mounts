using System;

namespace SithEngine;

[Title( "Sith Explosion Effect" )]
[Category( "Sith Engine" )]
[Icon( "local_fire_department" )]
[Library( "sith_explosion_effect" )]
public sealed class SithExplosionEffect : Component
{
	[Property] public float Lifetime { get; set; } = 0.55f;
	[Property] public float StartScale { get; set; } = 0.6f;
	[Property] public float EndScale { get; set; } = 2.2f;
	[Property] public string ExplosionMaterialUrl { get; set; }

	private static Model _quadModel;

	private float _age;
	private GameObject _billboard;
	private PointLight _flashLight;

	protected override void OnStart()
	{
		if ( Networking.IsHost )
			SithAwarenessSystem.Emit( Scene, SithAwarenessChannel.CombatDanger, WorldPosition, GameObject, 3.5f, GameObject, 1.8f, Sandbox.Npcs.StimulusKinds.Gunshot );

		_flashLight = GameObject.AddComponent<PointLight>();
		_flashLight.Radius = 256f;
		_flashLight.LightColor = new Color( 1.0f, 0.65f, 0.2f ) * 2.5f;

		if ( !string.IsNullOrWhiteSpace( ExplosionMaterialUrl ) &&
			Material.Load( ExplosionMaterialUrl ) is { } sourceMat )
		{
			var mat = sourceMat.CreateCopy();
			mat.Set( "FramesPerSecond", 12f );

			_billboard = new GameObject( true, "ExplosionSprite" )
			{
				Parent = GameObject,
				LocalScale = new Vector3( StartScale )
			};

			var mr = _billboard.AddComponent<ModelRenderer>();
			mr.Model = GetOrBuildQuadModel();
			mr.MaterialOverride = mat;
		}
	}

	protected override void OnUpdate()
	{
		_age += Time.Delta;
		float t = Math.Clamp( _age / MathF.Max( 0.05f, Lifetime ), 0f, 1f );

		if ( _flashLight.IsValid() )
			_flashLight.LightColor = new Color( 1.0f, 0.65f, 0.2f ) * (2.5f * (1f - t));

		if ( _billboard.IsValid() )
		{
			float s = float.Lerp( StartScale, EndScale, t );
			_billboard.LocalScale = new Vector3( s );

			if ( Scene.Camera is { } cam )
			{
				var toCam = cam.WorldPosition - _billboard.WorldPosition;
				if ( toCam.LengthSquared > 1e-4f )
					_billboard.WorldRotation = Rotation.LookAt( toCam.Normal, Vector3.Up );
			}
		}

		if ( _age >= Lifetime )
			GameObject.Destroy();
	}

	private static Model GetOrBuildQuadModel()
	{
		if ( _quadModel is not null && !_quadModel.IsError )
			return _quadModel;

		const float half = 24f;
		var n = Vector3.Forward;
		var tan = Vector3.Right;
		Vertex[] verts =
		[
			new( new Vector3( 0f, -half, -half ), n, tan, new Vector4( 0f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, half, -half ), n, tan, new Vector4( 1f, 1f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, half, half ), n, tan, new Vector4( 1f, 0f, 0f, 0f ) ) { Color = Color32.White },
			new( new Vector3( 0f, -half, half ), n, tan, new Vector4( 0f, 0f, 0f, 0f ) ) { Color = Color32.White },
		];
		int[] indices = [0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2];

		var mesh = new Mesh( Material.Load( "materials/default.vmat" ) );
		mesh.Bounds = new BBox( new Vector3( -2f, -half, -half ), new Vector3( 2f, half, half ) );
		mesh.CreateVertexBuffer( verts.Length, verts );
		mesh.CreateIndexBuffer( indices.Length, indices );

		return _quadModel = Model.Builder.AddMesh( mesh ).Create();
	}
}
