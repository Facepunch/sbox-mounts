namespace Source1;

internal sealed class SourceSurfaceLoader( SourceSurfaceDefinition definition ) : ResourceLoader<SourceGameMount>
{
	protected override object Load()
	{
		var parameters = definition.Parameters;
		return new Surface
		{
			Description = $"{definition.Name} ({Host.Title}, {definition.SourcePath})",
			Friction = parameters.Float( "friction" ),
			Elasticity = parameters.Float( "elasticity" ),
			Density = parameters.Float( "density" ),
			Tags = definition.GameMaterial switch
			{
				'A' or 'B' or 'F' or 'H' => "source1 flesh",
				'G' => "source1 grate",
				_ => "source1"
			},
			PrefabCollection = new()
			{
				BulletImpact = GetBulletImpact(),
				BulletImpactDecal = Host.GetImpactDecal( definition.GameMaterial )
			},
			ScrapeEffects = new()
			{
				RoughnessFactor = parameters.Float( "audioroughnessfactor", 1.0f ),
				RoughThreshold = parameters.Float( "scraperoughthreshold", 0.5f )
			},
			AudioSurface = definition.GameMaterial switch
			{
				'C' => AudioSurface.Concrete,
				'M' or 'G' or 'V' => AudioSurface.Metal,
				'D' or 'U' => AudioSurface.Soil,
				'N' => AudioSurface.Sand,
				'[' => AudioSurface.Snow,
				'S' => AudioSurface.Water,
				'T' => AudioSurface.Ceramic,
				'W' => AudioSurface.Wood,
				'Y' => AudioSurface.Glass,
				_ => AudioSurface.Generic
			},
			SoundCollection = new()
			{
				FootLeft = Host.GetSurfaceFootstep( definition, "stepleft" ),
				FootRight = Host.GetSurfaceFootstep( definition, "stepright" ),
				Bullet = Host.GetSurfaceSound( parameters.String( "bulletimpact" ) ),
				ImpactHard = Host.GetSurfaceSound( parameters.String( "impacthard" ) ),
				ImpactSoft = Host.GetSurfaceSound( parameters.String( "impactsoft" ) ),
				ScrapeRough = Host.GetSurfaceSound( parameters.String( "scraperough" ) ),
				ScrapeSmooth = Host.GetSurfaceSound( parameters.String( "scrapesmooth" ) ),
				Break = Host.GetSurfaceSound( parameters.String( "break" ) )
			}
		};
	}

	// The struck surface determines the effect, independently of the weapon's mount.
	GameObject GetBulletImpact()
	{
		var particle = definition.GameMaterial switch
		{
			'A' or 'H' => "blood_impact_yellow_01",
			'F' when definition.Name.Equals( "zombieflesh", System.StringComparison.OrdinalIgnoreCase ) => "blood_impact_yellow_01",
			'B' or 'F' => "blood_impact_red_01",
			'C' or 'T' => "impact_concrete",
			'D' or 'N' => "impact_dirt",
			'M' or 'V' => "impact_metal",
			'P' => "impact_computer",
			'W' => "impact_wood",
			'Y' => "impact_glass",
			'Z' => "warp_shield_impact",
			_ => null
		};

		if ( particle is not null && MountedEffects.Prefab( particle, Host.Ident ) is { } prefab )
			return prefab;

		// An empty slot inherits the engine's default dust, even on grate, clip and no_decal.
		return GameObject.GetPrefab( $"mount://{Host.Ident}/decals/no_impact.prefab" );
	}
}

internal sealed class SurfaceSoundLoader( SourceSoundDefinition definition, int? channel = null ) : ResourceLoader<SourceGameMount>
{
	internal IReadOnlyList<string> Waves => definition.Waves;
	protected override object Load() => SourceSoundEvents.Create( Host, definition, channel: channel );
}
