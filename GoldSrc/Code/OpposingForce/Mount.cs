using System;
using GoldSrc.HalfLife;
using GoldSrc.OpposingForce;

namespace GoldSrc;

public partial class OpposingForceMount
{
	internal const string GrappleSurfaceRoot = "mount://opfor/surfaces/grapple/";

	internal override bool IsAnimatedGameplayModel( string relativePath ) =>
		relativePath.Equals( SporePlant.ModelFile, StringComparison.OrdinalIgnoreCase );

	internal override GibPresentation? GetGibPresentation( string modelPath ) =>
		modelPath.EndsWith( "/models/strooper.mdl.vmdl", StringComparison.OrdinalIgnoreCase )
			? new( "mount://opfor/gearbox/models/strooper_gibs.mdl.vmdl", Head: -1, PieceCount: 6 )
			: base.GetGibPresentation( modelPath );

	internal override string MapCollisionSurfacePath( char type, string textureName ) =>
		textureName.StartsWith( "xeno_grapple", StringComparison.OrdinalIgnoreCase )
			? $"{GrappleSurfaceRoot}{GoldSrcSurfaces.Get( type ).Name}.surface"
			: base.MapCollisionSurfacePath( type, textureName );

	protected override Task Mount( MountContext context )
	{
		var mount = base.Mount( context );
		if ( !IsMounted ) return mount;

		foreach ( var surface in GoldSrcSurfaces.GetDefinitions( SurfaceProfile ) )
			context.Add( ResourceType.GameResource, $"surfaces/grapple/{surface.Name}.surface", new GoldSrcSurfaceLoader( surface ) );

		MountRifleAmmo( context, "5.56mm Belt", "w_saw_clip", MachineGun.AmmoPool, MachineGun.MagazineSize );
		MountRifleAmmo( context, "7.62mm Magazine", "w_m40a1clip", SniperRifle.AmmoPool, SniperRifle.MagazineSize );

		if ( FindMountPath( SporePlant.ModelFile ) is { } sporePlant )
		{
			var loader = new SporePlantLoader( sporePlant );
			loader.Tags.Add( "item" );
			context.Add( ResourceType.PrefabFile, "entities/items/ammo_spore.prefab", loader );
		}

		return Sandbox.Mounting.Directory.Mount( "hl1" );
	}

	private void MountRifleAmmo( MountContext context, string title, string model, string pool, int amount )
	{
		if ( FindMountPath( $"models/{model}.mdl" ) is not { } path ) return;
		var loader = new AmmoPickupLoader( title, path, pool, amount , 0 );
		loader.Tags.Add( "item" );
		context.Add( ResourceType.PrefabFile, $"entities/items/ammo_{pool}.prefab", loader );
	}
}
