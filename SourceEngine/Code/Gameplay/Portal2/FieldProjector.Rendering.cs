using System;

namespace Source1.Portal2;

public sealed partial class FieldProjector
{
	static Model _bridge, _funnel;
	readonly AnimationPlayer _animation = new();
	static readonly (string, bool)[] Clips = [("forward", true), ("backwards", true), ("reversal", false)];
	bool _lit, _reversed;
	SoundHandle _hum;

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer ) return;
		var reversed = Speed < 0;
		var powerChanged = _lit != Powered;
		if ( powerChanged )
		{
			_lit = Powered;
			var sound = Funnel ? (Powered ? "VFX.TbeamEmitterStart" : "VFX.TbeamEmitterEnd")
				: (Powered ? "World.LightBridgeOn" : "World.LightBridgeOff");
			if ( Sounds.Sound( sound, "portal2" ) is { } cue ) GameObject.PlaySound( cue );
		}

		if ( !Funnel ) return;
		if ( powerChanged || reversed != _reversed )
		{
			Emitter.PlaybackRate = Powered ? 1 : 0;
			_hum?.Stop();
			if ( Powered && Sounds.Sound( reversed ? "VFX.TBeamNegPolarity" : "VFX.TBeamPosPolarity", "portal2" ) is { } hum )
				_hum = GameObject.PlaySound( hum );
			_reversed = reversed;
			foreach ( var segment in _segments )
				if ( segment.IsValid() ) segment.GetComponent<ModelRenderer>().Attributes.Set( "Reverse", reversed );
		}
		if ( !Powered ) return;
		if ( !_animation.Ensure( Emitter, Clips ) ) return;
		if ( (_animation.Current == "forward" && reversed) || (_animation.Current == "backwards" && !reversed) )
			_animation.Play( "reversal", restart: true );
		if ( _animation.Current != "reversal" || _animation.Finished )
		{
			var clip = reversed ? "backwards" : "forward";
			if ( _animation.Current != clip ) _animation.Play( clip );
		}
		_animation.Tick();
	}

	protected override void OnDestroy() => _animation.Dispose();

	void AddVisual( GameObject go )
	{
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = Funnel ? _funnel ??= BuildModel( true ) : _bridge ??= BuildModel( false );
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		renderer.Attributes.Set( "Reverse", Speed < 0 );
	}

	static Model BuildModel( bool funnel )
	{
		var material = Material.Create( funnel ? "excursion_funnel.vmat" : "hard_light_bridge.vmat", "shaders/source1/portal_field.shader" );
		material.Set( "Funnel", funnel );
		void Texture( string slot, string name ) =>
			material.Set( slot, MountedEffects.SpriteTexture( "effects/" + name, "portal2" ) );
		Texture( "Pattern", funnel ? "tractor_beam_core" : "projected_wall" );
		Texture( "Detail", funnel ? "tractor_beam_core2" : "projected_wall_noise" );

		var mesh = new Mesh( material );
		var sides = funnel ? 48 : 1;
		var vertices = new Vertex[sides * 6];
		Vertex Corner( float u, float v )
		{
			var radial = new Vector3( 0, MathF.Cos( v * MathF.Tau ), MathF.Sin( v * MathF.Tau ) );
			var point = funnel ? radial * 0.5f : Vector3.Left * (v - 0.5f);
			return new( point.WithX( u - 0.5f ), funnel ? radial : Vector3.Up, Vector3.Forward, new Vector2( u, v ) );
		}

		for ( int i = 0; i < sides; i++ )
		{
			var a = (float)i / sides;
			var b = (float)(i + 1) / sides;
			vertices[i * 6] = Corner( 0, a );
			vertices[i * 6 + 1] = Corner( 1, a );
			vertices[i * 6 + 2] = Corner( 1, b );
			vertices[i * 6 + 3] = Corner( 0, a );
			vertices[i * 6 + 4] = Corner( 1, b );
			vertices[i * 6 + 5] = Corner( 0, b );
		}

		mesh.CreateVertexBuffer( vertices.Length, vertices );
		var bounds = new BBox( new Vector3( -0.5f ), new Vector3( 0.5f ) );
		mesh.Bounds = bounds;
		return Model.Builder.AddMesh( mesh ).WithViewBounds( bounds ).Create();
	}
}
