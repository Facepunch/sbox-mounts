// Generated from the supplied wolf3d_actordefs.lua by verification/blake_tables.py.
using System.Collections.Generic;
namespace BlakeStone;

internal static class ActorData
{
	internal static readonly Dictionary<string, ActorDef> All = new()
	{
		["aciddragon"] = new( "Acid Dragon", [1000, 2000, 4000, 5000], 79.6f, 1f, 90f, 700f, 2f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 9000, 0f, "stand", null, "Wolf3D.BStone.PODHALTSND", "Wolf3D.BStone.SPITATTACKSND", ["Wolf3D.BStone.PODDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 782, 15f ), new( 783, 8f ), new( 784, 15f ), new( 785, 8f )] ),
			["dead"] = new( false, true, [new( 789, 70f )] ),
			["die"] = new( false, false, [new( 794, 18f ), new( 790, 20f ), new( 791, 22f ), new( 792, 20f ), new( 793, 18f )] ),
			["pain"] = new( false, false, [new( 794, 15f )] ),
			["shoot"] = new( false, false, [new( 786, 10f, false, false, null, false, 0 ), new( 787, 10f, true, false, "aciddragonshot", false, 0 ), new( 788, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 782, 70f )] ),
		} ),
		["breatherbeast"] = new( "Breather Beast", [850, 1250, 2500, 3500], 73.7f, 1f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 6000, 0f, "stand", null, "Wolf3D.BStone.GGUARDHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.PODDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 743, 15f ), new( 744, 8f ), new( 745, 15f ), new( 746, 8f )] ),
			["dead"] = new( false, true, [new( 750, 70f )] ),
			["die"] = new( false, false, [new( 755, 18f ), new( 751, 20f ), new( 752, 22f ), new( 753, 20f ), new( 754, 18f )] ),
			["pain"] = new( false, false, [new( 755, 15f )] ),
			["shoot"] = new( false, false, [new( 747, 10f, false, false, null, false, 0 ), new( 748, 10f, true, false, null, false, 0 ), new( 749, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 743, 70f )] ),
		} ),
		["crate1"] = new( "Blastable Crate 1", [1, 1, 1, 1], 32f, 1f, 0f, 0f, 1f, 0f, 0f, false, true, true, false, false, false, true, true, false, false, false, false, false, false, 0, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 58, 70f )] ),
			["dead"] = new( false, true, [new( 58, 70f )] ),
			["die"] = new( false, false, [new( 698, 24f ), new( 699, 24f ), new( 700, 24f ), new( 701, 24f )] ),
			["stand"] = new( false, true, [new( 58, 70f )] ),
		} ),
		["crate2"] = new( "Blastable Crate 2", [1, 1, 1, 1], 32f, 1f, 0f, 0f, 1f, 0f, 0f, false, true, true, false, false, false, true, true, false, false, false, false, false, false, 0, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 59, 70f )] ),
			["dead"] = new( false, true, [new( 59, 70f )] ),
			["die"] = new( false, false, [new( 698, 24f ), new( 699, 24f ), new( 700, 24f ), new( 701, 24f )] ),
			["stand"] = new( false, true, [new( 59, 70f )] ),
		} ),
		["crate3"] = new( "Blastable Crate 3", [1, 1, 1, 1], 32f, 1f, 0f, 0f, 1f, 0f, 0f, false, true, true, false, false, false, true, true, false, false, false, false, false, false, 0, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 60, 70f )] ),
			["dead"] = new( false, true, [new( 60, 70f )] ),
			["die"] = new( false, false, [new( 698, 24f ), new( 699, 24f ), new( 700, 24f ), new( 701, 24f )] ),
			["stand"] = new( false, true, [new( 60, 70f )] ),
		} ),
		["cyborgwarrior"] = new( "Cyborg Warrior", [900, 1500, 3000, 4000], 82.5f, 0.992f, 90f, 700f, 2f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 7000, 0f, "stand", null, "Wolf3D.BStone.BLUEBOYHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.PODDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 756, 15f ), new( 757, 8f ), new( 758, 15f ), new( 759, 8f )] ),
			["dead"] = new( false, true, [new( 763, 70f )] ),
			["die"] = new( false, false, [new( 768, 18f ), new( 764, 20f ), new( 765, 22f ), new( 766, 20f ), new( 767, 18f )] ),
			["pain"] = new( false, false, [new( 768, 15f )] ),
			["shoot"] = new( false, false, [new( 760, 10f, false, false, null, false, 0 ), new( 761, 10f, true, false, null, false, 0 ), new( 762, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 756, 70f )] ),
		} ),
		["electroalien"] = new( "High Energy Plasma Alien", [18, 37, 112, 150], 50.1f, 0.809f, 90f, 700f, 1f, 0f, 0f, false, false, false, false, false, true, false, true, true, false, false, false, false, false, 5150, 0f, "appear", null, null, "Wolf3D.BStone.ELECTSHOTSND", [], new()
		{
			["appear"] = new( false, false, [new( 479, 14f ), new( 480, 14f ), new( 481, 14f )] ),
			["chase"] = new( false, true, [new( 482, 14f ), new( 483, 14f ), new( 484, 14f ), new( 485, 14f )] ),
			["dead"] = new( false, true, [new( 492, 70f )] ),
			["die"] = new( false, false, [new( 490, 14f ), new( 491, 14f ), new( 492, 14f )] ),
			["pain"] = new( false, false, [new( 486, 14f )] ),
			["shoot"] = new( false, false, [new( 487, 14f, false, false, null, false, 0 ), new( 488, 14f, true, false, "electroshot", true, 0 ), new( 489, 14f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 481, 70f )] ),
		} ),
		["electrosphere_d"] = new( "Plasma Sphere (Diagonal)", [1, 1, 1, 1], 32f, 1f, 90f, 0f, 1f, 0f, 0f, false, false, false, false, false, false, true, true, false, false, false, false, false, false, 0, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 497, 14f ), new( 498, 14f ), new( 499, 14f )] ),
			["dead"] = new( false, true, [new( 504, 70f )] ),
			["die"] = new( false, false, [new( 501, 14f ), new( 502, 14f ), new( 503, 14f ), new( 504, 14f )] ),
			["stand"] = new( false, true, [new( 497, 14f ), new( 498, 14f ), new( 499, 14f )] ),
		} ),
		["electrosphere_h"] = new( "Plasma Sphere (Horizontal)", [1, 1, 1, 1], 32f, 1f, 90f, 0f, 1f, 0f, 0f, false, false, false, false, false, false, true, true, false, false, false, false, false, false, 0, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 497, 14f ), new( 498, 14f ), new( 499, 14f )] ),
			["dead"] = new( false, true, [new( 504, 70f )] ),
			["die"] = new( false, false, [new( 501, 14f ), new( 502, 14f ), new( 503, 14f ), new( 504, 14f )] ),
			["stand"] = new( false, true, [new( 497, 14f ), new( 498, 14f ), new( 499, 14f )] ),
		} ),
		["electrosphere_v"] = new( "Plasma Sphere (Vertical)", [1, 1, 1, 1], 32f, 1f, 90f, 0f, 1f, 0f, 0f, false, false, false, false, false, false, true, true, false, false, false, false, false, false, 0, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 497, 14f ), new( 498, 14f ), new( 499, 14f )] ),
			["dead"] = new( false, true, [new( 504, 70f )] ),
			["die"] = new( false, false, [new( 501, 14f ), new( 502, 14f ), new( 503, 14f ), new( 504, 14f )] ),
			["stand"] = new( false, true, [new( 497, 14f ), new( 498, 14f ), new( 499, 14f )] ),
		} ),
		["floatingbomb"] = new( "Perscan Drone", [20, 40, 60, 85], 39.7f, 1f, 90f, 1f, 3f, 0f, 0f, false, false, false, false, false, false, false, false, false, false, false, false, true, false, 0, 0f, "stand", null, "Wolf3D.BStone.SCOUT_ALERTSND", null, ["Wolf3D.BStone.EXPLODE1SND", "Wolf3D.BStone.EXPLODE2SND"], new()
		{
			["chase"] = new( true, true, [new( 401, 13f ), new( 409, 8f ), new( 417, 13f ), new( 425, 8f )] ),
			["dead"] = new( false, true, [new( 440, 70f )] ),
			["die"] = new( false, false, [new( 433, 20f ), new( 434, 20f ), new( 435, 20f ), new( 436, 20f ), new( 437, 20f ), new( 438, 20f ), new( 439, 20f )] ),
			["stand"] = new( true, true, [new( 401, 70f )] ),
		} ),
		["generator"] = new( "Vital Defence Generator", [150, 175, 375, 450], 32f, 1f, 0f, 0f, 1f, 0f, 0f, false, true, false, false, false, false, true, false, false, false, false, false, false, false, 50000, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 446, 70f )] ),
			["dead"] = new( false, true, [new( 455, 16f ), new( 456, 16f ), new( 457, 16f )] ),
			["die"] = new( false, false, [new( 447, 7f ), new( 448, 7f ), new( 449, 7f ), new( 450, 7f ), new( 451, 7f ), new( 452, 7f ), new( 453, 7f ), new( 454, 7f )] ),
			["pain"] = new( false, false, [new( 458, 23f )] ),
			["stand"] = new( false, true, [new( 446, 70f )] ),
		} ),
		["geneticguard"] = new( "Genetic Guard", [20, 60, 180, 240], 76.6f, 0.94f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, true, true, false, false, 10000, 0f, "stand", null, "Wolf3D.BStone.GGUARDHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.GGUARDDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 505, 15f ), new( 506, 8f ), new( 507, 15f ), new( 508, 8f )] ),
			["dead"] = new( false, true, [new( 512, 70f )] ),
			["die"] = new( false, false, [new( 517, 18f ), new( 513, 20f ), new( 514, 22f ), new( 515, 20f ), new( 516, 18f )] ),
			["melee"] = new( false, false, [new( 509, 20f, false, false, null, false, 0 ), new( 510, 20f, true, true, null, false, 0 ), new( 511, 30f, false, false, null, false, 0 )] ),
			["pain"] = new( false, false, [new( 517, 15f )] ),
			["shoot"] = new( false, false, [new( 518, 20f, false, false, null, false, 0 ), new( 519, 20f, true, false, null, false, 0 ), new( 520, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 505, 70f )] ),
		} ),
		["goldstern"] = new( "Dr. Goldfire", [50, 63, 125, 188], 32f, 0.809f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, false, false, false, true, true, false, false, false, false, false, 5000, 0f, "stand", null, "Wolf3D.BStone.GOLDSTERNHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.GOLDSTERNLAUGHSND"], new()
		{
			["chase"] = new( true, true, [new( 317, 13f ), new( 325, 8f ), new( 333, 13f ), new( 341, 8f )] ),
			["dead"] = new( false, true, [new( 359, 70f )] ),
			["die"] = new( false, false, [new( 309, 77.5f ), new( 350, 77.5f ), new( 355, 77.5f ), new( 359, 77.5f )] ),
			["pain"] = new( false, false, [new( 349, 15f )] ),
			["shoot"] = new( false, false, [new( 352, 20f, false, false, null, false, 0 ), new( 353, 20f, true, false, null, false, 0 ), new( 354, 10f, false, false, null, false, 0 ), new( 353, 10f, true, false, null, false, 0 ), new( 354, 10f, false, false, null, false, 0 ), new( 353, 10f, true, false, null, false, 0 ), new( 354, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( true, true, [new( 309, 70f )] ),
		} ),
		["gurney"] = new( "Mutated Guard", [33, 37, 150, 200], 47.1f, 0.796f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 3750, 0f, "stand", null, "Wolf3D.BStone.GURNEYSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.GURNEYDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 600, 15f ), new( 601, 8f ), new( 602, 15f ), new( 603, 8f )] ),
			["dead"] = new( false, true, [new( 607, 70f )] ),
			["die"] = new( false, false, [new( 612, 18f ), new( 608, 20f ), new( 609, 22f ), new( 610, 20f ), new( 611, 18f )] ),
			["pain"] = new( false, false, [new( 612, 15f )] ),
			["shoot"] = new( false, false, [new( 604, 10f, false, false, null, false, 0 ), new( 605, 10f, true, false, null, false, 0 ), new( 606, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 600, 70f )] ),
		} ),
		["gurneywaitcontainer"] = new( "Mutated Guard (Asleep)", [1, 1, 1, 1], 32f, 1f, 0f, 0f, 1f, 0f, 0f, false, false, false, false, false, false, false, false, false, false, false, false, false, true, 0, 0f, "stand", "gurney", null, null, [], new()
		{
			["chase"] = new( false, true, [new( 595, 70f )] ),
			["dead"] = new( false, true, [new( 599, 70f )] ),
			["die"] = new( false, false, [new( 596, 15f ), new( 597, 15f ), new( 598, 15f )] ),
			["pain"] = new( false, false, [new( 595, 15f )] ),
			["shoot"] = new( false, false, [new( 595, 20f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 595, 70f )] ),
		} ),
		["hangterrot"] = new( "Automated Heavy Armored Robot Turret", [6, 9, 23, 28], 32f, 1f, 0f, 700f, 1f, 0f, 2f, false, false, false, false, false, false, false, false, true, false, false, false, false, false, 1050, 0f, "stand", null, "Wolf3D.BStone.TURRETSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.EXPLODE1SND", "Wolf3D.BStone.EXPLODE2SND"], new()
		{
			["chase"] = new( true, true, [new( 653, 70f )] ),
			["dead"] = new( false, true, [new( 667, 70f )] ),
			["die"] = new( false, false, [new( 663, 15f ), new( 664, 15f ), new( 665, 15f ), new( 666, 15f )] ),
			["pain"] = new( false, false, [new( 653, 10f )] ),
			["shoot"] = new( false, false, [new( 661, 10f, true, false, null, false, -1 ), new( 662, 20f, false, false, null, false, 0 ), new( 661, 10f, true, false, null, false, 1 ), new( 662, 20f, false, false, null, false, 0 )] ),
			["stand"] = new( true, true, [new( 653, 70f )] ),
		} ),
		["lcanalien"] = new( "Experimental Genetic Alien", [37, 75, 225, 300], 32f, 1f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, true, false, false, false, 6050, 0f, "stand", null, "Wolf3D.BStone.LCANHALTSND", "Wolf3D.BStone.SPITATTACKSND", ["Wolf3D.BStone.LCANDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 558, 15f ), new( 559, 8f ), new( 560, 15f ), new( 561, 8f )] ),
			["dead"] = new( false, true, [new( 565, 70f )] ),
			["die"] = new( false, false, [new( 570, 18f ), new( 566, 20f ), new( 567, 22f ), new( 568, 20f ), new( 569, 18f )] ),
			["melee"] = new( false, false, [new( 562, 20f, false, false, null, false, 0 ), new( 563, 20f, true, true, null, false, 0 ), new( 564, 30f, false, false, null, false, 0 )] ),
			["pain"] = new( false, false, [new( 570, 15f )] ),
			["shoot"] = new( false, false, [new( 571, 20f, false, false, null, false, 0 ), new( 572, 20f, true, false, "lcanshot", false, 0 ), new( 573, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 558, 70f )] ),
		} ),
		["lcanwaitcontainer"] = new( "Experimental Genetic Alien (Contained)", [1, 1, 1, 1], 32f, 1f, 0f, 0f, 1f, 0f, 0f, true, false, false, false, false, false, false, false, false, false, false, false, false, false, 0, 0f, "stand", "lcanalien", null, null, ["Wolf3D.BStone.LCANBREAKSND"], new()
		{
			["chase"] = new( false, true, [new( 553, 70f )] ),
			["dead"] = new( false, true, [new( 557, 70f )] ),
			["die"] = new( false, false, [new( 554, 15f ), new( 555, 15f ), new( 556, 15f )] ),
			["pain"] = new( false, false, [new( 553, 15f )] ),
			["shoot"] = new( false, false, [new( 553, 20f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 553, 70f )] ),
		} ),
		["liquid"] = new( "Fluid Alien", [47, 66, 163, 210], 58.9f, 0.927f, 270f, 700f, 1f, 0f, 0f, false, false, false, false, false, true, false, true, true, false, false, false, false, false, 12000, 0.285714285714f, "stand", null, null, null, ["Wolf3D.BStone.LIQUIDDIESND"], new()
		{
			["chase"] = new( false, true, [new( 613, 14f ), new( 614, 14f ), new( 615, 14f )] ),
			["dead"] = new( false, true, [new( 628, 70f )] ),
			["die"] = new( false, false, [new( 624, 20f ), new( 625, 20f ), new( 626, 20f ), new( 627, 20f )] ),
			["liquidstand"] = new( false, true, [new( 619, 40f )] ),
			["pain"] = new( false, false, [new( 623, 7f )] ),
			["rise"] = new( false, false, [new( 616, 12f ), new( 617, 12f ), new( 618, 12f )] ),
			["shoot"] = new( false, false, [new( 620, 12f, false, false, null, false, 0 ), new( 621, 12f, false, false, null, false, 0 ), new( 622, 12f, true, false, "liquidshot", false, 0 )] ),
			["sink"] = new( false, false, [new( 618, 15f ), new( 617, 15f ), new( 616, 15f )] ),
			["stand"] = new( false, true, [new( 613, 70f )] ),
		} ),
		["mechguardian"] = new( "Mech Guardian", [1050, 2500, 5000, 6000], 56f, 1f, 90f, 700f, 2f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 9000, 0f, "stand", null, "Wolf3D.BStone.BLUEBOYHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.DOGBOYDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 801, 15f ), new( 802, 8f ), new( 803, 15f ), new( 804, 8f )] ),
			["dead"] = new( false, true, [new( 808, 70f )] ),
			["die"] = new( false, false, [new( 813, 18f ), new( 809, 20f ), new( 810, 22f ), new( 811, 20f ), new( 812, 18f )] ),
			["pain"] = new( false, false, [new( 813, 15f )] ),
			["shoot"] = new( false, false, [new( 805, 10f, false, false, null, false, 0 ), new( 806, 10f, true, false, null, false, 0 ), new( 807, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 801, 70f )] ),
		} ),
		["mutanthuman1"] = new( "Experimental Mech-Sentinel", [27, 50, 155, 210], 53f, 0.966f, 90f, 700f, 2f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 5055, 0f, "stand", null, "Wolf3D.BStone.BLUEBOYHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.EXPLODE1SND", "Wolf3D.BStone.EXPLODE2SND"], new()
		{
			["chase"] = new( false, true, [new( 521, 15f ), new( 522, 8f ), new( 523, 15f ), new( 524, 8f )] ),
			["dead"] = new( false, true, [new( 528, 70f )] ),
			["die"] = new( false, false, [new( 533, 18f ), new( 529, 20f ), new( 530, 22f ), new( 531, 20f ), new( 532, 18f )] ),
			["pain"] = new( false, false, [new( 533, 15f )] ),
			["shoot"] = new( false, false, [new( 525, 10f, false, false, null, false, 0 ), new( 526, 10f, true, false, null, false, 0 ), new( 527, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 521, 70f )] ),
		} ),
		["mutanthuman2"] = new( "Mutant Human (Type 2)", [27, 50, 155, 210], 67.8f, 0.901f, 90f, 700f, 2f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, true, false, false, false, 6055, 0f, "stand", null, "Wolf3D.BStone.DOGBOYHALTSND", "Wolf3D.BStone.SPITATTACKSND", ["Wolf3D.BStone.DOGBOYDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 537, 15f ), new( 538, 8f ), new( 539, 15f ), new( 540, 8f )] ),
			["dead"] = new( false, true, [new( 544, 70f )] ),
			["die"] = new( false, false, [new( 549, 18f ), new( 545, 20f ), new( 546, 22f ), new( 547, 20f ), new( 548, 18f )] ),
			["melee"] = new( false, false, [new( 541, 20f, false, false, null, false, 0 ), new( 542, 20f, true, true, null, false, 0 ), new( 543, 30f, false, false, null, false, 0 )] ),
			["pain"] = new( false, false, [new( 549, 15f )] ),
			["shoot"] = new( false, false, [new( 550, 20f, false, false, null, false, 0 ), new( 551, 20f, true, false, "scanshot", false, 0 ), new( 552, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 537, 70f )] ),
		} ),
		["pod"] = new( "Pod Alien", [28, 60, 160, 210], 70.7f, 0.94f, 90f, 700f, 2f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, true, false, false, false, 5075, 0f, "stand", null, "Wolf3D.BStone.PODHALTSND", "Wolf3D.BStone.SPITATTACKSND", ["Wolf3D.BStone.PODDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 465, 15f ), new( 466, 8f ), new( 467, 15f ), new( 468, 8f )] ),
			["dead"] = new( false, true, [new( 475, 70f )] ),
			["die"] = new( false, false, [new( 473, 30f ), new( 474, 30f ), new( 475, 30f )] ),
			["melee"] = new( false, false, [new( 469, 8f, false, false, null, false, 0 ), new( 470, 8f, false, false, null, false, 0 ), new( 470, 20f, true, true, null, false, 0 ), new( 471, 30f, false, false, null, false, 0 )] ),
			["pain"] = new( false, false, [new( 472, 11f )] ),
			["shoot"] = new( false, false, [new( 476, 8f, false, false, null, false, 0 ), new( 477, 8f, false, false, null, false, 0 ), new( 478, 8f, true, false, "podshot", false, 0 )] ),
			["stand"] = new( false, true, [new( 465, 70f )] ),
		} ),
		["podegg"] = new( "Pod Egg", [1, 1, 1, 1], 32f, 1f, 0f, 0f, 1f, 0f, 0f, false, true, false, false, false, false, true, false, false, false, false, false, false, false, 0, 0f, "stand", null, null, null, [], new()
		{
			["chase"] = new( false, true, [new( 461, 70f )] ),
			["dead"] = new( false, true, [new( 461, 70f )] ),
			["die"] = new( false, false, [new( 462, 45f ), new( 463, 45f ), new( 464, 45f )] ),
			["stand"] = new( false, true, [new( 461, 70f )] ),
		} ),
		["proguard"] = new( "ProGuard", [43, 63, 150, 175], 38.3f, 0.875f, 90f, 700f, 4f, 0f, 0f, false, false, false, true, false, false, false, false, true, false, false, false, false, false, 5000, 0f, "stand", null, "Wolf3D.BStone.PROHALTSND", "Wolf3D.BStone.ATKBURSTRIFLESND", ["Wolf3D.BStone.PROGUARDDEATHSND", "Wolf3D.BStone.PRODEATH2SND"], new()
		{
			["chase"] = new( true, true, [new( 163, 13f ), new( 171, 8f ), new( 179, 13f ), new( 187, 8f )] ),
			["dead"] = new( false, true, [new( 201, 70f )] ),
			["die"] = new( false, false, [new( 196, 20f ), new( 197, 20f ), new( 198, 20f ), new( 200, 20f )] ),
			["pain"] = new( false, false, [new( 195, 15f )] ),
			["shoot"] = new( false, false, [new( 202, 20f, false, false, null, false, 0 ), new( 203, 20f, true, false, null, false, 0 ), new( 204, 10f, false, false, null, false, 0 ), new( 203, 10f, true, false, null, false, 0 ), new( 204, 10f, false, false, null, false, 0 ), new( 203, 10f, true, false, null, false, 0 ), new( 204, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( true, true, [new( 155, 70f )] ),
		} ),
		["rentacop"] = new( "Rent-A-Cop", [6, 9, 25, 38], 41.2f, 0.822f, 90f, 700f, 3f, 0f, 0f, false, false, false, true, false, false, false, false, true, false, false, false, false, false, 1025, 0f, "stand", null, "Wolf3D.BStone.HALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.RENTDEATH1SND", "Wolf3D.BStone.RENTDEATH2SND"], new()
		{
			["chase"] = new( true, true, [new( 114, 13f ), new( 122, 8f ), new( 130, 13f ), new( 138, 8f )] ),
			["dead"] = new( false, true, [new( 151, 70f )] ),
			["die"] = new( false, false, [new( 146, 17f ), new( 147, 17f ), new( 148, 17f ), new( 149, 17f )] ),
			["pain"] = new( false, false, [new( 150, 15f )] ),
			["shoot"] = new( false, false, [new( 152, 20f, false, false, null, false, 0 ), new( 153, 20f, true, false, null, false, 0 ), new( 154, 20f, false, false, null, false, 0 )] ),
			["stand"] = new( true, true, [new( 106, 70f )] ),
		} ),
		["reptilianwarrior"] = new( "Reptilian Warrior", [950, 1750, 3500, 4500], 63.4f, 1f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 8000, 0f, "stand", null, "Wolf3D.BStone.GGUARDHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", ["Wolf3D.BStone.SCANDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 769, 15f ), new( 770, 8f ), new( 771, 15f ), new( 772, 8f )] ),
			["dead"] = new( false, true, [new( 776, 70f )] ),
			["die"] = new( false, false, [new( 781, 18f ), new( 777, 20f ), new( 778, 22f ), new( 779, 20f ), new( 780, 18f )] ),
			["pain"] = new( false, false, [new( 781, 15f )] ),
			["shoot"] = new( false, false, [new( 773, 10f, false, false, null, false, 0 ), new( 774, 10f, true, false, null, false, 0 ), new( 775, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 769, 70f )] ),
		} ),
		["scanalien"] = new( "Experimental Genetic Alien", [30, 60, 180, 240], 32f, 1f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, true, false, false, false, 3750, 0f, "stand", null, "Wolf3D.BStone.SCANHALTSND", "Wolf3D.BStone.SPITATTACKSND", ["Wolf3D.BStone.SCANDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 579, 15f ), new( 580, 8f ), new( 581, 15f ), new( 582, 8f )] ),
			["dead"] = new( false, true, [new( 586, 70f )] ),
			["die"] = new( false, false, [new( 591, 18f ), new( 587, 20f ), new( 588, 22f ), new( 589, 20f ), new( 590, 18f )] ),
			["melee"] = new( false, false, [new( 583, 20f, false, false, null, false, 0 ), new( 584, 20f, true, true, null, false, 0 ), new( 585, 30f, false, false, null, false, 0 )] ),
			["pain"] = new( false, false, [new( 591, 15f )] ),
			["shoot"] = new( false, false, [new( 592, 20f, false, false, null, false, 0 ), new( 593, 20f, true, false, "scanshot", false, 0 ), new( 594, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 579, 70f )] ),
		} ),
		["scanwaitcontainer"] = new( "Experimental Genetic Alien (Contained)", [1, 1, 1, 1], 32f, 1f, 0f, 0f, 1f, 0f, 0f, true, false, false, false, false, false, false, false, false, false, false, false, false, false, 0, 0f, "stand", "scanalien", null, null, ["Wolf3D.BStone.SCANBREAKSND"], new()
		{
			["chase"] = new( false, true, [new( 574, 70f )] ),
			["dead"] = new( false, true, [new( 578, 70f )] ),
			["die"] = new( false, false, [new( 575, 15f ), new( 576, 15f ), new( 577, 15f )] ),
			["pain"] = new( false, false, [new( 574, 15f )] ),
			["shoot"] = new( false, false, [new( 574, 20f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 574, 70f )] ),
		} ),
		["scientist"] = new( "Biotech (General Scientist)", [6, 9, 23, 28], 32f, 0.783f, 90f, 700f, 3f, 0.5f, 0f, true, false, false, true, false, false, false, false, true, false, false, false, false, false, 500, 0f, "stand", null, "Wolf3D.BStone.SCIENTISTHALTSND", "Wolf3D.BStone.ATKCHARGEDSND", [], new()
		{
			["chase"] = new( true, true, [new( 267, 13f ), new( 275, 8f ), new( 283, 13f ), new( 291, 8f )] ),
			["dead"] = new( false, true, [new( 305, 70f )] ),
			["die"] = new( false, false, [new( 300, 15f ), new( 301, 15f ), new( 302, 15f ), new( 304, 15f )] ),
			["pain"] = new( false, false, [new( 299, 15f )] ),
			["shoot"] = new( false, false, [new( 306, 6f, false, false, null, false, 0 ), new( 307, 20f, true, false, null, false, 0 ), new( 308, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( true, true, [new( 259, 70f )] ),
		} ),
		["spidermutant"] = new( "Spider Mutant", [800, 1000, 2000, 3000], 66.3f, 1.005f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, true, false, false, false, true, false, false, false, false, false, 5000, 0f, "stand", null, "Wolf3D.BStone.SCANHALTSND", "Wolf3D.BStone.SPITATTACKSND", ["Wolf3D.BStone.BLUEBOYDEATHSND"], new()
		{
			["chase"] = new( false, true, [new( 724, 15f ), new( 725, 8f ), new( 726, 15f ), new( 727, 8f )] ),
			["dead"] = new( false, true, [new( 731, 70f )] ),
			["die"] = new( false, false, [new( 736, 18f ), new( 732, 20f ), new( 733, 22f ), new( 734, 20f ), new( 735, 18f )] ),
			["pain"] = new( false, false, [new( 736, 15f )] ),
			["shoot"] = new( false, false, [new( 728, 10f, false, false, null, false, 0 ), new( 729, 10f, true, false, "spidermutantshot", false, 0 ), new( 730, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( false, true, [new( 724, 70f )] ),
		} ),
		["swat"] = new( "SWAT Guard", [88, 112, 325, 425], 38.3f, 0.862f, 90f, 700f, 3f, 0f, 0f, false, false, false, false, false, false, false, false, true, true, false, false, false, false, 7025, 0f, "stand", null, "Wolf3D.BStone.SWATHALTSND", "Wolf3D.BStone.ATKBURSTRIFLESND", ["Wolf3D.BStone.SWATDIESND", "Wolf3D.BStone.SWATDEATH2SND"], new()
		{
			["chase"] = new( true, true, [new( 213, 13f ), new( 221, 8f ), new( 229, 13f ), new( 237, 8f )] ),
			["dead"] = new( false, true, [new( 251, 70f )] ),
			["die"] = new( false, false, [new( 246, 20f ), new( 247, 20f ), new( 248, 20f ), new( 250, 20f )] ),
			["pain"] = new( false, false, [new( 245, 15f )] ),
			["shoot"] = new( false, false, [new( 252, 10f, false, false, null, false, 0 ), new( 253, 20f, true, false, null, false, 0 ), new( 254, 10f, false, false, null, false, 0 ), new( 253, 10f, true, false, null, false, 0 ), new( 254, 10f, false, false, null, false, 0 ), new( 253, 10f, true, false, null, false, 0 ), new( 254, 10f, false, false, null, false, 0 )] ),
			["stand"] = new( true, true, [new( 205, 70f )] ),
			["unwound"] = new( false, false, [new( 258, 10f ), new( 257, 10f ), new( 256, 10f ), new( 255, 10f )] ),
			["wound"] = new( false, false, [new( 255, 10f ), new( 256, 10f ), new( 257, 10f ), new( 258, 10f )] ),
		} ),
		["volatiletransport"] = new( "Volatile Material Transport", [17, 25, 63, 75], 32f, 1f, 90f, 0f, 1f, 0f, 0f, false, false, false, false, false, false, true, false, false, false, false, false, true, false, 2025, 0f, "stand", null, null, null, ["Wolf3D.BStone.EXPLODE1SND", "Wolf3D.BStone.EXPLODE2SND"], new()
		{
			["chase"] = new( true, true, [new( 360, 13f ), new( 368, 8f ), new( 376, 13f ), new( 384, 8f )] ),
			["dead"] = new( false, true, [new( 400, 70f )] ),
			["die"] = new( false, false, [new( 392, 20f ), new( 393, 20f ), new( 394, 20f ), new( 395, 20f ), new( 396, 20f ), new( 397, 20f ), new( 398, 20f ), new( 399, 20f ), new( 400, 20f )] ),
			["stand"] = new( true, true, [new( 360, 70f )] ),
		} ),
	};
	internal static int Sound( string cue ) => cue switch
	{
		"Wolf3D.BStone.ATKBURSTRIFLESND" => 2,
		"Wolf3D.BStone.ATKCHARGEDSND" => 1,
		"Wolf3D.BStone.ATKGRENADESND" => 46,
		"Wolf3D.BStone.ATKIONCANNONSND" => 0,
		"Wolf3D.BStone.BLUEBOYDEATHSND" => 18,
		"Wolf3D.BStone.BLUEBOYHALTSND" => 51,
		"Wolf3D.BStone.CLAWATTACKSND" => 56,
		"Wolf3D.BStone.CLOSEDOORSND" => 4,
		"Wolf3D.BStone.DOGBOYDEATHSND" => 21,
		"Wolf3D.BStone.DOGBOYHALTSND" => 14,
		"Wolf3D.BStone.ELECAPPEARSND" => 28,
		"Wolf3D.BStone.ELECARCDAMAGESND" => 25,
		"Wolf3D.BStone.ELECDIESND" => 29,
		"Wolf3D.BStone.ELECTSHOTSND" => 27,
		"Wolf3D.BStone.EXPLODE1SND" => 11,
		"Wolf3D.BStone.EXPLODE2SND" => 35,
		"Wolf3D.BStone.GGUARDDEATHSND" => 17,
		"Wolf3D.BStone.GGUARDHALTSND" => 12,
		"Wolf3D.BStone.GOLDSTERNHALTSND" => 8,
		"Wolf3D.BStone.GOLDSTERNLAUGHSND" => 24,
		"Wolf3D.BStone.GURNEYDEATHSND" => 41,
		"Wolf3D.BStone.GURNEYSND" => 31,
		"Wolf3D.BStone.HALTSND" => 9,
		"Wolf3D.BStone.HTECHDOORCLOSESND" => 6,
		"Wolf3D.BStone.HTECHDOOROPENSND" => 5,
		"Wolf3D.BStone.INFORMANTDEATHSND" => 7,
		"Wolf3D.BStone.INFORMDEATH2SND" => 39,
		"Wolf3D.BStone.INFORMDEATH3SND" => 40,
		"Wolf3D.BStone.LCANBREAKSND" => 44,
		"Wolf3D.BStone.LCANDEATHSND" => 37,
		"Wolf3D.BStone.LCANHALTSND" => 36,
		"Wolf3D.BStone.LIQUIDDIESND" => 30,
		"Wolf3D.BStone.OPENDOORSND" => 3,
		"Wolf3D.BStone.PODDEATHSND" => 49,
		"Wolf3D.BStone.PODHALTSND" => 50,
		"Wolf3D.BStone.PODHATCHSND" => 26,
		"Wolf3D.BStone.PRODEATH2SND" => 42,
		"Wolf3D.BStone.PRODEATH3SND" => 43,
		"Wolf3D.BStone.PROGUARDDEATHSND" => 13,
		"Wolf3D.BStone.PROHALTSND" => 16,
		"Wolf3D.BStone.PUNCHATTACKSND" => 57,
		"Wolf3D.BStone.RENTDEATH1SND" => 10,
		"Wolf3D.BStone.RENTDEATH2SND" => 34,
		"Wolf3D.BStone.SCANBREAKSND" => 45,
		"Wolf3D.BStone.SCANDEATHSND" => 23,
		"Wolf3D.BStone.SCANHALTSND" => 15,
		"Wolf3D.BStone.SCIDEATH2SND" => 53,
		"Wolf3D.BStone.SCIDEATH3SND" => 54,
		"Wolf3D.BStone.SCIENTISTDEATHSND" => 20,
		"Wolf3D.BStone.SCIENTISTHALTSND" => 19,
		"Wolf3D.BStone.SPITATTACKSND" => 55,
		"Wolf3D.BStone.SWATDEATH2SND" => 48,
		"Wolf3D.BStone.SWATDEATH3SND" => 52,
		"Wolf3D.BStone.SWATDIESND" => 47,
		"Wolf3D.BStone.SWATHALTSND" => 22,
		"Wolf3D.BStone.WARPINSND" => 32,
		"Wolf3D.BStone.WARPOUTSND" => 33,
		_ => -1
	};
	internal static Attacker Portrait( string kind ) => kind switch
	{
		"aciddragon" => new( "ACID DRAGON", 782, 1, 4 ),
		"breatherbeast" => new( "BREATHER BEAST", 743, 1, 4 ),
		"cyborgwarrior" => new( "CYBORG WARRIOR", 756, 1, 4 ),
		"electroalien" => new( "HIGH ENERGY PLASMA ALIEN", 482, 1, 4 ),
		"electrosphere_d" => new( "PLASMA SPHERE", 497, 1, 3 ),
		"electrosphere_h" => new( "PLASMA SPHERE", 497, 1, 3 ),
		"electrosphere_v" => new( "PLASMA SPHERE", 497, 1, 3 ),
		"floatingbomb" => new( "PERSCAN DRONE EXPLOSION", 401, 1, 4 ),
		"geneticguard" => new( "HIGH-SECURITY GENETIC GUARD", 505, 1, 4 ),
		"goldstern" => new( "DR GOLDFIRE", 324, 8, 4 ),
		"gurney" => new( "MUTATED GUARD", 600, 1, 4 ),
		"hangterrot" => new( "AUTOMATED HEAVY ARMORED ROBOT TURRET", 653, 1, 8 ),
		"lcanalien" => new( "EXPERIMENTAL GENETIC ALIEN", 558, 1, 4 ),
		"liquid" => new( "FLUID ALIEN", 620, 1, 3 ),
		"mechguardian" => new( "BIO-MECH GUARDIAN", 801, 1, 4 ),
		"mutanthuman1" => new( "EXPERIMENTAL MECH-SENTINEL", 521, 1, 4 ),
		"mutanthuman2" => new( "EXPERIMENTAL MUTANT HUMAN", 537, 1, 4 ),
		"pod" => new( "POD ALIEN", 465, 1, 4 ),
		"proguard" => new( "STAR SENTINEL", 170, 8, 4 ),
		"rentacop" => new( "SECTOR PATROL", 121, 8, 4 ),
		"reptilianwarrior" => new( "REPTILIAN WARRIOR", 769, 1, 4 ),
		"scanalien" => new( "EXPERIMENTAL GENETIC ALIEN", 579, 1, 4 ),
		"scientist" => new( "BIO-TECH", 274, 8, 4 ),
		"spidermutant" => new( "SPIDER MUTANT", 724, 1, 4 ),
		"swat" => new( "ALIEN PROTECTOR", 220, 8, 4 ),
		_ => default
	};
	internal static LaserOrigin Muzzle( string kind ) => kind switch
	{
		"breatherbeast" => new( 25.26f, -13.53f, 0f, true ),
		"cyborgwarrior" => new( 27.52f, -0.9f, 0f, false ),
		"geneticguard" => new( 3.01f, 10f, 0f, false ),
		"goldstern" => new( -0.66f, 10.83f, 0f, false ),
		"gurney" => new( 3.16f, 4.96f, 0f, false ),
		"hangterrot" => new( -3.61f, 30.5f, 0f, false ),
		"mechguardian" => new( 19.5f, -6.5f, -21f, false ),
		"mutanthuman1" => new( 16f, 0f, -26f, false ),
		"proguard" => new( 2.5f, 0.6f, 0f, false ),
		"rentacop" => new( 4.2f, 8.5f, 0f, false ),
		"reptilianwarrior" => new( 11.28f, -5.41f, 0f, false ),
		"scientist" => new( 2.71f, 7.67f, 0f, false ),
		"swat" => new( 3.01f, -1.8f, 0f, false ),
		_ => default
	};
}
