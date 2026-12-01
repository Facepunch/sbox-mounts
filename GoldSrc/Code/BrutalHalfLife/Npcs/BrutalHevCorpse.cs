using GoldSrc.HalfLife;
using GoldSrc.Maps;
using Gib = GoldSrc.HalfLife.Gib;

namespace GoldSrc.BrutalHalfLife;

[Title( "Dead HEV Suit" ), Category( "Brutal Half-Life" )]
[NpcDefinition( "monster_hevsuit_dead", "player", MonsterClass.HumanPassive, 30, 0, 0, 0, Mount = "bhl" )]
public sealed class BrutalHevCorpse : BrutalPosedCorpse, CorpseDamage.IGibEffect
{
	public enum Position { Back, Sitting, Stomach, Table }
	static readonly string[] BodyParts = ["head", "torso", "leftarm", "rightarm", "leftleg", "rightleg"];

	[Property] public Position Pose { get; set; }
	[Property, Hide] public int Body { get; set; }
	[Property, Hide] public Relay GibOutput { get; set; }

	internal override string PoseName => Pose switch
	{
		Position.Sitting => "deadsitting",
		Position.Stomach => "deadstomach",
		Position.Table => "deadtable",
		_ => "deadback"
	};

	internal void ApplyMapProperties( Bsp.Entity entity )
	{
		Pose = (Position)entity.GetInt( "pose" );
		Body = entity.GetInt( "body" );
	}

	internal override void SetBody()
	{
		var random = AppearanceRandom();
		for ( var i = 0; i < BodyParts.Length; i++ )
		{
			var authored = (Body >> i) & 1;
			Renderer.SetBodyGroup( BodyParts[i], random.Next( 101 ) < 30 ? random.Next( 2 ) : authored );
		}
	}

	void CorpseDamage.IGibEffect.ScatterGibs( BBox hull, Vector3 eye, Vector3 direction, Npc.BloodColor blood )
	{
		var body = 0;
		for ( var i = 0; i < BodyParts.Length; i++ )
			body |= (Renderer.GetBodyGroup( BodyParts[i] ) & 1) << i;

		GibOutput?.Trigger( GameObject );
		ScatterHevGibs( hull, eye, direction, blood, body, Game.Random.Next(), Renderer.Model.ResourcePath );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ScatterHevGibs( BBox hull, Vector3 eye, Vector3 direction, Npc.BloodColor blood, int body, int seed, string sourceModel )
	{
		if ( Sandbox.Mounting.Directory.Get( "bhl" ) is not BrutalHalfLifeMount mount ) return;
		var directory = sourceModel[..(sourceModel.LastIndexOf( '/' ) + 1)];
		var flesh = Model.Load( directory + "hgibs1.mdl.vmdl" );
		var suit = Model.Load( directory + "hgibs2.mdl.vmdl" );
		var random = new System.Random( seed );
		var index = 0;

		bool Intact( int group ) => (body & (1 << group)) == 0;

		void Spawn( Model model, int part, bool head = false )
		{
			if ( !model.IsValid() || model.IsError ) return;
			var point = head ? eye : random.VectorInCube( hull ) + Vector3.Up;
			var velocity = head
				? new Vector3( random.Float( -100, 100 ), random.Float( -100, 100 ), random.Float( 200, 300 ) )
				: (direction + random.VectorInCube( 0.25f )) * random.Float( 300, 400 ) * 2;
			Gib.SpawnTracked( model, "parts", part, point, velocity, blood, Gib.ScatterKeyFor( seed, ++index ),
				random: random, bloodMount: mount );
		}

		if ( Intact( 0 ) )
		{
			if ( random.Next( 101 ) < 50 ) Spawn( suit, 9, head: true );
			else Spawn( flesh, 0, head: true );
		}

		if ( Intact( 1 ) ) Spawn( flesh, 2 );
		Spawn( flesh, 5 );
		if ( Intact( 1 ) )
		{
			Spawn( flesh, 1 );
			Spawn( flesh, random.Next( 101 ) < 50 ? 3 : 6 );
		}

		// The native right arm branch produces a gib for both variants used by player.mdl.
		if ( Intact( 2 ) ) Spawn( suit, 10 );
		Spawn( suit, 10 );

		for ( var leg = 4; leg < BodyParts.Length; leg++ )
		{
			if ( !Intact( leg ) ) continue;
			if ( random.Next( 101 ) < 50 ) Spawn( suit, 11 );
			else Spawn( flesh, 4 );
		}
	}
}
