namespace GoldSrc;

public partial class HalfLifeMModMount
{
	internal override void MountAmmoPickups( MountContext context, Dictionary<string, string> models ) =>
		HalfLifeMMod.AmmoPickups.Mount( context, models );
}
