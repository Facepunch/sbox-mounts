using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

internal sealed class ArmagonPrefab( string game ) : MonsterPrefab( game, "progs/armalegs.mdl", "Armagon", 140, 140, 48, 108, "lwalk" )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer legs, string path, string game )
	{
		var torsoPath = Host.AssetPath( game, "progs/armabody.mdl", "vmdl" );
		var npc = go.AddComponent<Armagon>();
		npc.EyeHeight = 84;
		ConfigureMonster( npc, legs, 2500, Graph.Load( $"{path}/lstand.frames.ag" ), Graph.Load( $"{path}/lwalk.frames.ag" ) );
		npc.LegsFire = Graph.Load( $"{path}/lsfire.frames.ag" );
		npc.LegsWalkFire = Graph.Load( $"{path}/lw0fir.frames.ag" );
		npc.LegsTransition = Graph.Load( $"{path}/tranl.frames.ag" );
		npc.Death = Graph.Load( $"{path}/ldie.frames.ag" );
		if ( torsoPath is not null && Model.Load( torsoPath ) is { IsError: false } model )
		{
			npc.Torso = new GameObject( legs.GameObject, true, "Torso" ).AddComponent<SkinnedModelRenderer>();
			npc.Torso.Model = model;
			npc.Torso.UseAnimGraph = true;
			npc.TorsoIdle = npc.Torso.Animation.Graph = Graph.Load( $"{torsoPath}/bstand.frames.ag" );
			npc.TorsoWalk = Graph.Load( $"{torsoPath}/bwalk.frames.ag" );
			npc.TorsoFire = Graph.Load( $"{torsoPath}/bsfire.frames.ag" );
			npc.TorsoWalkFire = Graph.Load( $"{torsoPath}/bw0fir.frames.ag" );
			npc.TorsoTransition = Graph.Load( $"{torsoPath}/tranb.frames.ag" );
			npc.TorsoDeath = Graph.Load( $"{torsoPath}/bdie.frames.ag" );
		}
		string Sound( string name ) => Host.AssetPath( game, $"sound/armagon/{name}.wav", "vsnd" );
		npc.RepelSound = Sound( "repel" );
		npc.PainSound = Sound( "pain" );
		npc.FootfallSound = Sound( "footfall" );
		npc.ServoSound = Sound( "servo" );
		npc.MissileSound = Host.AssetPath( game, "sound/weapons/sgun1.wav", "vsnd" );
		npc.DeathSound = Sound( "death" );
		npc.Gibs = new[] { "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		npc.ExplosionSprite = Host.AssetPath( game, "progs/s_explod.spr", "sprite" );
		npc.ExplosionSound = Host.AssetPath( game, "sound/misc/longexpl.wav", "vsnd" );
		npc.ShortExplosionSound = Host.AssetPath( game, "sound/misc/shortexp.wav", "vsnd" );
		var weapon = AddAttack<ArmagonAttack>( go, "Armagon weapons", range: 2048, delay: 0.1f );
		weapon.Missile = Model.Load( Host.AssetPath( game, "progs/missile.mdl", "vmdl" ) );
		weapon.Bolt = Model.Load( Host.AssetPath( game, "progs/lasrspik.mdl", "vmdl" ) );
		weapon.LaserSound = Host.AssetPath( game, "sound/hipweap/laserg.wav", "vsnd" );
		weapon.Ricochet = Host.AssetPath( game, "sound/hipweap/laserric.wav", "vsnd" );
		weapon.Impact = Host.AssetPath( game, "sound/enforcer/enfstop.wav", "vsnd" );
		weapon.ExplosionSprite = npc.ExplosionSprite;
		weapon.ExplosionSound = Host.AssetPath( game, "sound/weapons/r_exp3.wav", "vsnd" );
		npc.Weapon = weapon;
	}
}
