using Sandbox;
using Sandbox.Mounting;
using ParticleSnapshot = SourceEngine2.Formats.ParticleSnapshot;
using System;
using System.Collections.Generic;
using System.Linq;
using KV = System.Collections.Generic.Dictionary<string, object>;

namespace SourceEngine2.Base;

sealed partial class ParticleConverter( KV data, Content content, ParticleConverter parent, GameObject root )
{
	readonly KV[] initializers = data.Entries( "m_Initializers" ).ToArray();
	readonly KV[] operators = data.Entries( "m_Operators" ).ToArray();
	readonly KV[] renderers = VisibleRenderers( data );

	static KV[] VisibleRenderers( KV data )
	{
		// Bloom runs on the finished frame. Avoid drawing the extra bloom pass into the main view.
		var all = data.Entries( "m_Renderers" ).ToArray();
		if ( !all.Any( r => r.Flag( "m_bOnlyRenderInEffectsBloomPass" ) ) ) return all;
		var visible = all.Where( r => !r.Flag( "m_bOnlyRenderInEffectsBloomPass" ) ).ToArray();
		return visible.Length == 0 ? all : visible;
	}

	public GameObject Root { get; } = root;
	ParticleEffect Effect { get; set; }

	public void Configure( float delay )
	{
		// A container can supply transforms to its children without simulating any particles.
		if ( renderers.Length == 0 && data.Index( "m_nInitialParticles" ) == 0 && !data.Entries( "m_Emitters" ).Any() ) return;

		var go = Root;
		var effect = Effect = go.AddComponent<ParticleEffect>();
		effect.MaxParticles = Math.Max( 1, data.Index( "m_nMaxParticles", 1000 ) );
		ConfigureAppearance( effect );
		ConfigureMotion( go, effect );
		var count = ConfigurePointCloud( go, effect );
		AddEmitters( go, delay, count );

		foreach ( var constraint in data.Entries( "m_Constraints" ) )
		{
			if ( constraint.Text( "_class" ) == "C_OP_ConstrainDistance" )
			{
				var limit = go.AddComponent<ParticleDistanceConstraint>();
				limit.Minimum = constraint.Number( "m_fMinDistance" );
				limit.Maximum = constraint.Number( "m_fMaxDistance", float.MaxValue );
				limit.Offset = constraint.Vector( "m_CenterOffset" );
			}
			if ( constraint.Text( "_class" ) != "C_OP_WorldTraceConstraint" ) continue;

			effect.Collision = true;
			effect.Bounce = constraint.Number( "m_flBounceAmount" );
			effect.Friction = 1 - constraint.Number( "m_flSlideAmount" );
			effect.DieOnCollisionChance = constraint.Flag( "m_bKillonContact" ) ? 1 : 0;
			effect.CollisionRadius = constraint.Number( "m_flRadiusScale", 1 );
		}

		foreach ( var renderer in renderers )
		{
			switch ( renderer.Text( "_class" ) )
			{
				case "C_OP_RenderSprites":
				case "C_OP_RenderTrails":
					AddSprite( go, effect, renderer );
					break;
				case "C_OP_RenderProjected":
					AddDecals( go, renderer );
					break;
				case "C_OP_RenderModels":
					AddModels( go, renderer );
					break;
				case "C_OP_RenderDeferredLight":
				case "C_OP_RenderStandardLight":
				case "C_OP_RenderOmni2Light":
					var light = go.AddComponent<ParticleLightRenderer>();
					light.MaximumLights = renderer.Index( "m_nMaxAllowed", 8 );
					light.CastShadows = renderer.Flag( "m_bCastShadows" );
					light.Scale = renderer.Number( "m_flRadiusMultiplier", 1 ) * 0.5f;
					light.Brightness = renderer.Number( "m_flIntensity", renderer.Number( "m_flAlphaScale", 1 ) );
					break;
				case "C_OP_RenderRopes":
				case "C_OP_RenderCables":
					var line = go.AddComponent<LineRenderer>();
					go.AddComponent<ParticleLine>().Line = line;
					var config = line.Texturing;
					var texture = TextureName( renderer );
					if ( content.FindDependency( texture, ResourceType.Texture ) is { } rope )
						config.Texture = Texture.Load( rope, false );
					if ( content.FindDependency( renderer.Text( "m_hMaterial" ), ResourceType.Material ) is { } cable )
						config.Material = Material.Load( cable );
					line.Texturing = config;
					line.UseVectorPoints = true;
					line.VectorPoints = [];
					line.Opaque = renderer.Text( "_class" ) == "C_OP_RenderCables";
					line.Additive = Additive( renderer );
					line.CastShadows = line.Opaque;
					line.Lighting = line.Opaque;
					break;
			}
		}
	}

	int ConfigurePointCloud( GameObject go, ParticleEffect effect )
	{
		if ( data.Text( "m_hSnapshot" ) is not { } path || content.ReadDependency( path ) is not { } bytes ) return 0;
		var snapshot = new ParticleSnapshot( bytes );
		ParticlePointCloud cloud = null;
		foreach ( var op in initializers )
		{
			if ( op.Text( "_class" ) != "C_INIT_InitFromCPSnapshot" || op.Index( "m_nControlPointNumber" ) != data.Index( "m_nSnapshotControlPoint" ) ) continue;
			cloud ??= go.AddComponent<ParticlePointCloud>();
			cloud.Shuffle |= op.Flag( "m_bRandom" );
			cloud.Reverse |= op.Flag( "m_bReverse" );
			var source = op.Index( "m_nAttributeToRead" );
			switch ( op.Index( "m_nAttributeToWrite" ) )
			{
				case 0:
					cloud.Positions = snapshot.Vectors( source == 17 ? "scratch_vec" : source == 6 ? "color" : "position" );
					break;
				case 2:
					cloud.Velocities = snapshot.Vectors( source == 0 ? "position" : source == 2 ? "velocity" : "scratch_vec" );
					break;
				case 3: cloud.Sizes = snapshot.Scalars( source == 18 ? "scratch_float" : "radius", 2 ); break;
				case 6:
					cloud.Colors = snapshot.Vectors( "color" );
					if ( cloud.Colors is not null ) effect.ApplyColor = false;
					break;
				case 7:
					cloud.Opacities = snapshot.Scalars( "opacity" );
					if ( cloud.Opacities is not null ) effect.ApplyAlpha = false;
					break;
				case 21: cloud.Normals = snapshot.Vectors( "normal" ); break;
			}
		}
		return snapshot.Count;
	}

	static string TextureName( KV renderer ) =>
		renderer.Text( "m_hTexture" ) ?? renderer.Entries( "m_vecTexturesInput" )
			.FirstOrDefault( layer => layer.Flag( "m_bEnabled", true ) ).Text( "m_hTexture" );

	static bool Additive( KV renderer ) => renderer.Flag( "m_bAdditive" ) || renderer.Text( "m_nOutputBlendMode" ) is
		"PARTICLE_OUTPUT_BLEND_MODE_ADD" or "PARTICLE_OUTPUT_BLEND_MODE_HALF_BLEND_ADD" or
		"PARTICLE_OUTPUT_BLEND_MODE_LIGHTEN" or "PARTICLE_OUTPUT_BLEND_MODE_BLEND_ADD";

	void AddSprite( GameObject go, ParticleEffect effect, KV renderer )
	{
		var path = content.FindDependency( TextureName( renderer ), ResourceType.Texture );
		// Some games ship effects without their referenced sprite. Never use a glow as a refraction normal.
		if ( path is null && !renderer.Flag( "m_bRefract" ) )
			path = content.FindDependency( "materials/particle/particle_glow_01.vtex", ResourceType.Texture );
		if ( path is null ) return;
		var draw = go.AddComponent<ParticleSpriteRenderer>();
		draw.Sprite = GameResource.Load<Sprite>( path + "/static.sprite" );
		draw.Additive = Additive( renderer );
		if ( renderer.Flag( "m_bRefract" ) )
		{
			draw.Refraction = true;
			draw.NormalTexture = draw.RenderTexture;
			draw.RefractionStrength = renderer.Value( "m_flRefractAmount", 1 );
		}
		if ( renderer == renderers[0] && draw.RenderTexture is { SequenceCount: > 0 } sheet )
		{
			int first = (int)effect.SequenceId.Evaluate( 0, 0 );
			int frames = sheet.GetSequenceFrameCount( first );
			if ( frames > 0 )
			{
				// The sprite renderer advances in cycles per second, even on a sheet authored in FPS.
				if ( renderer.Flag( "m_bAnimateInFPS" ) )
					effect.SequenceSpeed = renderer.Value( "m_flAnimationRate", 0.1f, 1f / frames );
				var lifetime = initializers.FirstOrDefault( i => i.Text( "_class" ) == "C_INIT_SequenceLifeTime" );
				if ( lifetime.Number( "m_flFramerate" ) is > 0 and var fps )
					effect.Lifetime = frames / fps;
			}
		}
		draw.Lighting = initializers.Any( op => op.Text( "_class" ) == "C_INIT_ColorLitPerParticle" )
			|| renderer.Number( "m_flDiffuseAmount" ) > 0 && renderer.Number( "m_flSelfIllumAmount" ) < 1;
		draw.Shadows = renderer.Flag( "m_bParticleShadows" );
		draw.Scale = renderer.Number( "m_flRadiusScale", 1 );
		draw.DepthFeather = renderer.Number( "m_flFeatheringMaxDist" );
		if ( data.Flag( "m_bShouldSort" ) ) draw.SortMode = ParticleSpriteRenderer.ParticleSortMode.ByDistance;
		draw.Alignment = renderer.GetValueOrDefault( "m_nOrientationType" )?.ToString() switch
		{
			"2" or "PARTICLE_ORIENTATION_WORLD_Z_ALIGNED" => ParticleSpriteRenderer.BillboardAlignment.RotateToCamera,
			"5" or "PARTICLE_ORIENTATION_FULL_3AXIS_ROTATION" => ParticleSpriteRenderer.BillboardAlignment.Object,
			"3" or "PARTICLE_ORIENTATION_ALIGN_TO_PARTICLE_NORMAL" => ParticleSpriteRenderer.BillboardAlignment.Particle,
			_ => ParticleSpriteRenderer.BillboardAlignment.LookAtCamera
		};
		if ( renderer.Text( "_class" ) != "C_OP_RenderTrails" ) return;

		draw.FaceVelocity = true;
		draw.VelocityStretch = true;
		draw.LeadingTrail = false;
		draw.StretchFadeIn = renderer.Number( "m_flLengthFadeInTime" );
		draw.StretchLengthLimits = new( renderer.Number( "m_flMinLength" ), renderer.Number( "m_flMaxLength", 2000 ) );
		var length = initializers.FirstOrDefault( i => i.Text( "_class" ) == "C_INIT_RandomTrailLength" || i.Index( "m_nOutputField" ) == 10 );
		draw.StretchTime = length.Text( "_class" ) == "C_INIT_RandomTrailLength"
			? ParticleData.Range( length.Number( "m_flMinLength", 0.1f ), length.Number( "m_flMaxLength", 0.1f ) )
			: length.Value( "m_InputValue", 0.1f );
	}

	void AddDecals( GameObject go, KV renderer )
	{
		var decals = renderer.Entries( "m_vecProjectedMaterials" ).Select( v => v.Text( "m_hMaterial" ) )
			.Append( renderer.Text( "m_hProjectedMaterial" ) )
			.Select( name => content.FindDependency( name, ResourceType.Material ) )
			.Where( path => path is not null )
			.Select( path => GameResource.Load<DecalDefinition>( path + "/projected.decal" ) )
			.Where( decal => decal?.ColorTexture is not null ).ToList();
		if ( decals.Count == 0 ) return;
		var draw = go.AddComponent<ParticleProjection>();
		draw.Decals = decals;
		draw.Depth = new( renderer.Number( "m_flMinProjectionDepth" ), renderer.Number( "m_flMaxProjectionDepth" ) );
		draw.AlignToNormal = renderer.Flag( "m_bOrientToNormal" );
	}

	void AddModels( GameObject go, KV renderer )
	{
		var models = renderer.Entries( "m_ModelList" )
			.Select( item => content.FindDependency( item.Text( "m_model" ), ResourceType.Model ) )
			.Where( path => path is not null ).Select( path => Model.Load( path ) )
			.Where( model => model is { IsError: false } ).ToList();
		if ( models.Count == 0 ) return;
		var draw = go.AddComponent<ParticleModelRenderer>();
		draw.Choices = models.ConvertAll( model => (ParticleModelRenderer.ModelEntry)model );
		draw.Scale = renderer.Number( "m_flRadiusScale", 1 ) * 0.5f;
		draw.CastShadows = !renderer.Flag( "m_bDisableShadows" );
		if ( content.FindDependency( renderer.Text( "m_hOverrideMaterial" ), ResourceType.Material ) is { } material )
			draw.MaterialOverride = Material.Load( material );
	}
}
