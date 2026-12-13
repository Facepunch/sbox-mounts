using Quake.Mods.Hipnotic;

namespace Quake;

partial class MapBuilder
{
	private Exploder AddHipnoticExploder( BSP.Entity entity, GameObject world )
	{
		var blast = CreateExploder<Exploder>( entity, world );
		float damage = entity.GetFloat( "dmg" );
		blast.Damage = damage == 0 ? 120 : System.MathF.Max( 0, damage );
		blast.Sound = Host.AssetPath( PakDir, blast.Damage < 120 ? "sound/misc/shortexp.wav" : "sound/misc/longexpl.wav", "vsnd" );
		blast.Volume = entity.GetNonZeroFloat( "volume", 1 );
		blast.Attenuation = entity.GetNonZeroFloat( "speed", 1 );
		blast.Particles = (entity.SpawnFlags & 1) != 0;
		return blast;
	}

	private T CreateExploder<T>( BSP.Entity entity, GameObject world, bool fireTargets = true ) where T : Exploder, new()
	{
		var go = new GameObject( world, true, entity.TargetName ?? entity.TypeName )
			{ WorldPosition = entity.Position, NetworkMode = NetworkMode.Object };
		var blast = go.AddComponent<T>();
		blast.Delay = entity.GetFloat( "delay" );
		blast.Sprite = Host.AssetPath( PakDir, "progs/s_explod.spr", "sprite" );
		RegisterInput( entity.TargetName, blast, nameof( blast.Activate ), passUser: true );
		RegisterRemoval( entity.TargetName, blast );
		if ( fireTargets ) Wire( entity.GetString( "target" ), entity.GetString( "killtarget" ), 0, action => blast.OnExplode = action );
		return blast;
	}
}
