using Sandbox.Animation;

namespace Quake.Mods.Hipnotic;

internal sealed class GremlinPrefab( string game ) : MonsterPrefab( game, "progs/grem.mdl", "Gremlin", 144 / 1.5f, 80, height: 56 )
{
	protected override void Configure( GameObject go, SkinnedModelRenderer renderer, string path, string game )
	{
		Graph Clip( string name ) => Graph.Load( $"{path}/{name}.ag" );
		string Sound( string name ) => Host.AssetPath( game, $"sound/{name}.wav", "vsnd" );
		var npc = go.AddComponent<Gremlin>();
		go.AddComponent<BaseInventoryComponent>().ManualPumping = true;
		npc.Renderer = renderer;
		npc.DisplayName = "Gremlin";
		npc.MaxHealth = 101;
		npc.Health = 100;
		npc.EyeHeight = 49;
		npc.Idle = renderer.Animation.Graph = Clip( "stand.loop" );
		npc.Run = Clip( "run.loop" );
		npc.Claw = Clip( "attk" );
		npc.Lunge = Clip( "lunge" );
		npc.Jump = Clip( "jump.frames" );
		npc.Pain = Clip( "pain" );
		npc.ArmedIdle = Clip( "glook.loop" );
		npc.ArmedRun = Clip( "grun.loop" );
		npc.ArmedPain = Clip( "gpain" );
		npc.Fire = Clip( "gfire" );
		npc.Feed = Clip( "maul.loop" );
		npc.Birth = Clip( "spawn" );
		npc.BiteSound = Sound( "demon/dhit2" );
		npc.Death = Clip( "death" );
		npc.DeathC = Clip( "flip" );
		npc.Gibs = new[] { "h_grem", "gib1", "gib2", "gib3" }.Select( name => Host.AssetPath( game, $"progs/{name}.mdl", "vmdl" ) ).ToArray();
		npc.GibSound = Sound( "player/udeath" );
		npc.DeathSound = Sound( "grem/death" );
		npc.AttackSound = Sound( "grem/attack" );
		npc.PainSounds = [Sound( "grem/pain1" ), Sound( "grem/pain2" ), Sound( "grem/pain3" )];
		npc.Weapon = AddAttack<GremlinClaws>( go, "Claws", range: 320, delay: 1.1f );
	}
}
