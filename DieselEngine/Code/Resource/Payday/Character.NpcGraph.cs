using Sandbox.Animation;

namespace Diesel;

partial class PaydayCharacter
{
	Graph npcGraph;

	Dictionary<string, Dictionary<string, float>[]> NpcMasks()
	{
		return AnimationPlans.ToDictionary( p => p.Key, p =>
		{
			var layers = p.Value.Layers;
			var weights = Bones.ToDictionary( b => b.Name, b => Math.Max( 0, 1 - layers.Sum( l => l.Weight * l.Mask.GetValueOrDefault( b.Name ) ) ) );
			return layers.Select( layer => Bones.ToDictionary( b => b.Name, b =>
			{
				float weight = layer.Weight * layer.Mask.GetValueOrDefault( b.Name );
				weights[b.Name] += weight;
				return weight > 0 ? weight / weights[b.Name] : 0;
			} ) ).ToArray();
		} );
	}

	internal Graph GetNpcGraph( BundleDatabase db )
	{
		if ( npcGraph is not null ) return npcGraph;
		string path = Model.ResourcePath;
		var builder = Graph.Builder;
		builder.WithSkeleton( GetSkeleton( path ) );
		var names = AnimationPlans.Keys.Where( k => k is not ("reload" or "reference") ).OrderBy( k => k == "idle" ? 0 : 1 ).ToArray();
		var selected = builder.IdParameter( "action", names );
		var times = AnimationPlans.Keys.Where( k => k is "reload" or "special" )
			.ToDictionary( k => k, k => builder.FloatParameter( k + "_time" ) );
		var reloadWeight = builder.FloatParameter( "reload_weight" );
		var clips = AnimationPlans.Values.SelectMany( p => p.Layers ).Select( l => l.Source ).Distinct()
			.ToDictionary( source => source, source => BuildClip( db, source, path, $"{path}/npc/{IdString.Hash( source ):x16}.anim" ) );
		GraphBuilder.Node StatePose( string action, GraphBuilder.Node basis )
		{
			var plan = AnimationPlans[action];
			var layers = builder.Layers( basis );
			for ( int i = 0; i < plan.Layers.Length; i++ )
			{
				var clip = clips[plan.Layers[i].Source];
				var input = action is "reload" or "special"
					? builder.TimeControlledClip( clip, times[action], new() { SampleRootMotion = false } )
					: builder.Clip( clip, new() { Looping = plan.Loop, SampleRootMotion = false } );
				layers.AddLayer( input, new()
				{
					BoneMask = builder.BoneMask( $"{action}_{i}" ),
					Weight = action == "reload" ? reloadWeight : builder.Constant( 1f ),
					IgnoreEvents = true
				} );
			}
			return layers;
		}
		var machine = builder.StateMachine();
		var states = names.ToDictionary( name => name, name => machine.AddState( StatePose( name, builder.ReferencePose() ) ) );
		foreach ( string from in names )
			foreach ( string to in names )
			{
				if ( from == to ) continue;
				bool locomotion = (from.StartsWith( "walk" ) || from.StartsWith( "run" )) && (to.StartsWith( "walk" ) || to.StartsWith( "run" ));
				machine.AddTransition( states[from], states[to], builder.IdCompare( selected, to ), new GraphBuilder.TransitionSettings
				{
					Duration = AnimationPlans[to].BlendFrom( AnimationPlans[from].State ),
					TimeMode = locomotion ? GraphBuilder.TransitionTimeMode.MatchSourceTime : GraphBuilder.TransitionTimeMode.None,
					CanBeForced = true
				} );
			}
		GraphBuilder.Node root = machine;
		if ( AnimationPlans.ContainsKey( "reload" ) ) root = StatePose( "reload", root );
		return npcGraph = builder.Create( root, $"{path}/npc.vanmgrph" );
	}
}
