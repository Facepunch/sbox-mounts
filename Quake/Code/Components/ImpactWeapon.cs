namespace Quake;

public abstract class ImpactWeapon : Weapon
{
	private ParticleEffect impacts;
	private byte[] palette;

	protected void EmitImpact( Vector3 position, Vector3 velocity, bool blood, int count )
	{
		if ( Application.IsHeadless ) return;
		if ( palette is null )
		{
			var renderer = PickupRenderer ?? HolderRenderer;
			if ( renderer?.Model?.ResourcePath is not { } path || Sandbox.Mounting.Directory.Get( "quake" )?.GetByPath( path ) is not AliasModel model ) return;
			palette = model.Palette;
		}

		if ( !impacts.IsValid() )
		{
			impacts = Splash.Create( "Weapon impacts", position, 0.5f );
		}
		Splash.EmitImpact( impacts, position, velocity, palette, blood ? 73 : 0, count );
	}
}
