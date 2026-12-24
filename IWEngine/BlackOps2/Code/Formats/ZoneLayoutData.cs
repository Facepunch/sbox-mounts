namespace BlackOps2.Formats;

/// <summary>
/// Black Ops II zone structure layouts: which pointers each structure holds and how much data follows them.
/// One structure per line, read by ZoneLayout. Generated; layout facts derived from bo2-zombies-rebuild (Apache-2.0).
/// </summary>
static class ZoneLayoutData
{
	public const string Text = """
pools 1:PhysPreset:1:1:4 2:PhysConstraints:3:1:4 3:DestructibleDef:4:1:4 4:XAnimParts:6:1:4 5:XModel:7:1:4 6:Material:9:1:4 7:TechniqueSet:16:1:4 8:Image:18:1:4 9:Sound:21:1:4 10:SoundPatch:22:1:4 11:ClipMap:25:1:4 12:ClipMapPvs:25:1:4 13:ComWorld:26:1:4 14:GameWorldSp:28:1:4 15:GameWorldMp:29:1:4 16:MapEnts:31:1:4 17:GfxWorld:42:1:4 18:LightDef:44:1:4 20:Font:45:1:4 21:FontIcon:46:1:4 22:MenuList:47:1:4 23:Menu:50:1:8 24:Localize:51:1:4 25:Weapon:144:1:4 29:Attachment:52:1:4 30:AttachmentUnique:53:1:4 31:WeaponCamo:54:1:4 32:SndDriverGlobals:55:1:4 33:Fx:56:1:4 34:ImpactFx:57:1:4 41:RawFile:58:1:4 42:StringTable:59:1:4 43:Leaderboard:60:1:4 44:XGlobals:63:1:4 45:Ddl:64:1:4 46:Glasses:65:1:4 47:EmblemSet:71:1:4 48:ScriptParseTree:72:1:4 49:KeyValuePairs:73:1:4 50:VehicleDef:78:1:4 51:MemoryBlock:80:1:4 52:AddonMapEnts:82:1:4 53:Tracer:83:1:4 54:SkinnedVerts:84:1:4 55:Qdb:85:1:4 56:Slug:86:1:4 57:FootstepTable:87:1:4 58:FootstepFxTable:88:1:4 59:ZBarrier:90:1:4
XModelPieces T 8 S { L p:0:0 #12 } X p:0:0 N r:8:4:I32 M p:8:0 0 0 #4 { L b:0:0 * n #16 F { C 91 b:0:16 0 } }
PhysPreset T 10 S { L p:0:0 #84 } P 5 X p:0:0 X p:28:0 O
PhysConstraint T 11 S { L p:0:0 #168 } X p:20:0 X p:36:0 A 9 1 4 p:140:0
PhysConstraints T 12 S { L p:0:0 #2696 } P 5 X p:0:0 N #16 F { C 2 p:8:168 0 } O
DestructibleDef T 13 S { L p:0:0 #24 } P 5 X p:0:0 A 7 1 4 p:4:0 A 7 1 4 p:8:0 N r:13:12:I32 M p:16:0 0 0 #4 { L b:0:0 * n #312 F { C 93 b:0:312 0 } } O
XAnimIndices T 14 S { L p:0:0 #4 } I != < r:15:14:U16 #256 #0 { N r:15:44:U32 M p:0:0 0 0 #1 { L b:0:0 * n #1 } } { N r:15:44:U32 M p:0:0 0 0 #2 { L b:0:0 * n #2 } }
XAnimParts T 15 S { L p:0:0 #104 } P 5 X p:0:0 N r:15:33:U8 M p:64:0 0 0 #2 { L b:0:0 * n #2 } N r:15:34:U8 M p:96:0 0 0 #4 { L b:0:0 * n #8 F { C 94 b:0:8 0 } } N #1 M p:100:0 0 0 #4 { C 95 b:0:0 1 } N r:15:4:U16 M p:68:0 0 0 #1 { L b:0:0 * n #1 } N r:15:6:U16 M p:72:0 0 0 #2 { L b:0:0 * n #2 } N r:15:8:U16 M p:76:0 0 0 #4 { L b:0:0 * n #4 } N r:15:40:U32 M p:80:0 0 0 #2 { L b:0:0 * n #2 } N r:15:10:U16 M p:84:0 0 0 #1 { L b:0:0 * n #1 } N r:15:12:U16 M p:88:0 0 0 #4 { L b:0:0 * n #4 } C 5 p:92:0 0 O
XModel T 19 S { L p:0:0 #248 } P 5 X p:0:0 N r:19:4:U8 M p:8:0 1 0 #2 { L b:0:0 * n #2 } N - r:19:4:U8 r:19:5:U8 M p:12:0 1 0 #1 { L b:0:0 * n #1 } N - r:19:4:U8 r:19:5:U8 M p:16:0 1 0 #2 { L b:0:0 * n #8 } N * - r:19:4:U8 r:19:5:U8 #4 M p:20:0 1 0 #4 { L b:0:0 * n #4 } N r:19:4:U8 M p:24:0 1 0 #1 { L b:0:0 * n #1 } N r:19:4:U8 M p:28:0 1 0 #4 { L b:0:0 * n #32 } N r:19:6:U8 M p:32:0 0 0 #16 { L b:0:0 * n #80 F { C 97 b:0:80 0 } } N r:19:6:U8 M p:36:0 0 0 #4 { L b:0:0 * n #4 F { A 9 1 4 b:0:4 } } N r:19:156:I32 M p:152:0 0 0 #4 { L b:0:0 * n #44 F { C 98 b:0:44 0 } } N r:19:4:U8 M p:164:0 0 0 #4 { L b:0:0 * n #44 } N r:19:6:U8 M p:200:0 0 0 #4 { L b:0:0 * n #4 } A 1 1 4 p:216:0 N r:19:220:U8 M p:224:0 0 0 #4 { L b:0:0 * n #4 F { C 99 b:0:4 0 } } A 3 1 4 p:228:0 O
MaterialInfo T 22 S { L p:0:0 #48 } X p:0:0
Material T 23 S { L p:0:0 #112 } P 5 C 8 p:0:0 0 A 16 1 4 p:92:0 N r:23:84:U8 M p:96:0 1 0 #4 { L b:0:0 * n #16 F { C 100 b:0:16 0 } } N r:23:85:U8 M p:100:0 1 0 #16 { L b:0:0 * n #32 } N r:23:86:U8 M p:104:0 1 0 #8 { L b:0:0 * n #20 } A 9 1 4 p:108:0 O
GfxPixelShaderLoadDef T 24 S { L p:0:0 #8 } N r:24:4:U32 M p:0:0 0 0 #1 { L b:0:0 * n #1 }
MaterialPixelShaderProgram T 25 S { L p:0:0 #12 } C 10 p:4:0 0
MaterialPixelShader T 26 S { L p:0:0 #16 } X p:0:0 C 11 p:4:0 0
GfxVertexShaderLoadDef T 27 S { L p:0:0 #8 } N r:27:4:U32 M p:0:0 0 0 #1 { L b:0:0 * n #1 }
MaterialVertexShaderProgram T 28 S { L p:0:0 #12 } C 13 p:4:0 0
MaterialVertexShader T 29 S { L p:0:0 #16 } X p:0:0 C 14 p:4:0 0
MaterialTechniqueSet T 30 S { L p:0:0 #152 } P 5 X p:0:0 N #36 B p:8:0 F { E b:0:4 1 #4 { C 102 e:0:0 1 } } O
GfxTexture T 31 S { L p:0:0 #4 } P 0 N #1 M p:0:0 1 1 #4 { C 103 b:0:0 1 } O
GfxImage T 35 S { L p:0:0 #80 } P 5 X p:72:0 C 17 p:0:0 0 O
SndRuntimeAssetBank T 37 S { L p:0:0 #2338 } X p:0:0 X p:4:0
SndLoadedAssets T 38 S { L p:0:0 #28 } X p:0:0 X p:4:0 N r:38:12:U32 M p:16:0 0 0 #4 { L b:0:0 * n #20 } N r:38:20:U32 M p:24:0 0 0 #2048 { L b:0:0 * n #1 }
SndBank T 39 S { L p:0:0 #4756 } P 5 X p:0:0 N r:39:4:U32 M p:8:0 0 0 #4 { L b:0:0 * n #20 F { C 104 b:0:20 0 } } N r:39:4:U32 M p:12:0 0 0 #4 { L b:0:0 * n #4 } N r:39:16:U32 M p:20:0 0 0 #4 { L b:0:0 * n #100 } N r:39:24:U32 M p:28:0 0 0 #4 { L b:0:0 * n #76 F { C 105 b:0:76 0 } } C 19 p:32:0 0 C 19 p:2370:0 0 C 20 p:4708:0 0 N r:39:4736:U32 M p:4740:0 0 0 #4 { L b:0:0 * n #8 } O
SndPatch T 40 S { L p:0:0 #12 } P 5 X p:0:0 N r:40:4:U32 M p:8:0 0 0 #4 { L b:0:0 * n #4 } O
ClipInfo T 41 S { L p:0:0 #72 } N r:41:0:I32 M p:4:0 1 0 #4 { L b:0:0 * n #20 } N r:41:8:U32 M p:12:0 1 0 #4 { L b:0:0 * n #12 F { C 106 b:0:12 0 } } N r:41:16:U32 M p:20:0 1 0 #4 { L b:0:0 * n #12 F { C 107 b:0:12 0 } } N r:41:24:U32 M p:28:0 1 0 #4 { L b:0:0 * n #20 F { C 110 b:0:20 0 } } N r:41:32:U32 M p:36:0 1 0 #2 { L b:0:0 * n #2 } N r:41:40:U32 M p:44:0 0 0 #4 { L b:0:0 * n #12 } N r:41:48:U32 M p:52:0 0 0 #2 { L b:0:0 * n #2 } N r:41:56:U16 M p:60:0 1 0 #128 { L b:0:0 * n #96 F { C 111 b:0:96 0 } } N r:41:56:U16 M p:64:0 1 0 #128 { L b:0:0 * n #24 } N r:41:56:U16 M p:68:0 1 0 #4 { L b:0:0 * n #4 }
cmodel_t T 43 S { L p:0:0 #76 } P 0 N #1 M p:28:0 1 1 #4 { C 23 b:0:0 1 } O
clipMap_t T 44 S { L p:0:0 #332 } P 5 X p:0:0 C 23 p:8:0 0 P 0 N #1 M p:80:0 1 1 #4 { C 23 b:0:0 1 } O N r:44:84:U32 M p:88:0 0 0 #4 { L b:0:0 * n #84 F { C 112 b:0:84 0 } } N r:44:92:U32 M p:96:0 0 0 #4 { L b:0:0 * n #8 F { C 113 b:0:8 0 } } N r:44:100:U32 M p:104:0 0 0 #4 { L b:0:0 * n #44 } N r:44:108:U32 M p:112:0 0 0 #4 { L b:0:0 * n #12 } N r:44:116:I32 M p:120:0 0 0 #2 { L b:0:0 * n #6 } N * / + * #3 r:44:116:I32 #31 #32 #4 M p:124:0 0 0 #1 { L b:0:0 * n #1 } N r:44:128:I32 M p:132:0 0 0 #4 { L b:0:0 * n #16 } N r:44:136:I32 M p:140:0 0 0 #16 { L b:0:0 * n #32 } N r:44:144:U32 M p:148:0 0 0 #4 { L b:0:0 * n #76 F { C 24 b:0:76 0 } } N * r:44:152:I32 r:44:156:I32 M p:160:0 0 0 #1 { L b:0:0 * n #1 } A 31 1 4 p:168:0 N #1 M p:172:0 1 0 #16 { C 111 b:0:0 1 } C 24 p:176:0 0 N r:44:254:U16 M p:264:0 0 0 #4 { L b:0:0 * n #84 F { C 114 b:0:84 0 } } N r:44:256:U16 M p:268:0 0 0 #4 { L b:0:0 * n #84 F { C 114 b:0:84 0 } } P 1 N r:44:254:U16 M p:272:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:44:256:U16 M p:276:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:44:254:U16 M p:280:0 0 0 #4 { L b:0:0 * n #20 } O P 1 N r:44:256:U16 M p:284:0 0 0 #4 { L b:0:0 * n #20 } O P 1 N r:44:258:U16 M p:288:0 0 0 #4 { L b:0:0 * n #8 } O P 1 N r:44:260:U16 M p:292:0 0 0 #4 { L b:0:0 * n #8 } O P 1 N r:44:254:U16 M p:296:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:44:256:U16 M p:300:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:44:258:U16 M p:304:0 0 0 #4 { L b:0:0 * n #32 } O P 1 N r:44:260:U16 M p:308:0 0 0 #4 { L b:0:0 * n #32 } O N r:44:312:I32 M p:316:0 0 0 #4 { L b:0:0 * n #168 F { C 2 b:0:168 0 } } P 1 N r:44:320:I32 M p:324:0 0 0 #4 { L b:0:0 * n #3188 } O O
ComWorld T 45 S { L p:0:0 #16 } P 5 X p:0:0 N r:45:8:U32 M p:12:0 0 0 #4 { L b:0:0 * n #196 F { C 116 b:0:196 0 } } O
PathData T 46 S { L p:0:0 #40 } N + r:46:0:U32 #128 M p:8:0 0 0 #4 { L b:0:0 * n #144 F { C 118 b:0:144 0 } } P 1 N + r:46:0:U32 #128 M p:12:0 0 0 #16 { L b:0:0 * n #16 } O N r:46:16:I32 M p:20:0 0 0 #1 { L b:0:0 * n #1 } N r:46:24:I32 M p:28:0 0 0 #1 { L b:0:0 * n #1 } N r:46:32:I32 M p:36:0 0 0 #4 { L b:0:0 * n #16 F { C 121 b:0:16 0 } }
GameWorldSp T 47 S { L p:0:0 #44 } P 5 X p:0:0 C 27 p:4:0 0 O
GameWorldMp T 48 S { L p:0:0 #44 } P 5 X p:0:0 C 27 p:4:0 0 O
MapTriggers T 49 S { L p:0:0 #24 } N r:49:0:U32 M p:4:0 1 0 #4 { L b:0:0 * n #8 } N r:49:8:U32 M p:12:0 1 0 #4 { L b:0:0 * n #32 } N r:49:16:U32 M p:20:0 1 0 #4 { L b:0:0 * n #20 }
MapEnts T 50 S { L p:0:0 #36 } P 5 X p:0:0 N r:50:8:I32 M p:4:0 0 0 #1 { L b:0:0 * n #1 } C 30 p:12:0 0 O
GfxWorldStreamInfo T 51 S { L p:0:0 #16 } N r:51:0:I32 M p:4:0 0 0 #16 { L b:0:0 * n #48 } N r:51:8:I32 M p:12:0 0 0 #4 { L b:0:0 * n #4 }
GfxWorldDpvsPlanes T 56 S { L p:0:0 #16 } N r:65:8:I32 M p:4:0 1 0 #4 { L b:0:0 * n #20 } N r:65:12:I32 M p:8:0 0 0 #2 { L b:0:0 * n #2 } P 1 N * r:56:0:I32 #512 M p:12:0 0 0 #4 { L b:0:0 * n #4 } O
GfxWorldVertexData0 T 57 S { L p:0:0 #8 } N r:59:32:U32 M p:0:0 0 0 #128 { L b:0:0 * n #1 }
GfxWorldVertexData1 T 58 S { L p:0:0 #8 } N r:59:44:U32 M p:0:0 0 0 #128 { L b:0:0 * n #1 }
GfxWorldDraw T 59 S { L p:0:0 #68 } N r:59:0:U32 M p:4:0 0 0 #4 { L b:0:0 * n #76 F { C 124 b:0:76 0 } } P 1 N r:59:0:U32 M p:8:0 0 0 #4 { L b:0:0 * n #4 } O N r:59:12:I32 M p:16:0 0 0 #4 { L b:0:0 * n #8 F { C 125 b:0:8 0 } } P 1 N r:59:12:I32 M p:20:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N r:59:12:I32 M p:24:0 0 0 #4 { L b:0:0 * n #4 } O C 34 p:36:0 0 C 35 p:48:0 0 N r:59:56:I32 M p:60:0 0 0 #2 { L b:0:0 * n #2 }
GfxLightGrid T 60 S { L p:0:0 #72 } N + - R:60:0:U16 + #10 * r:60:20:U32 #2 R:60:0:U16 + #4 * r:60:20:U32 #2 #1 M p:28:0 0 0 #2 { L b:0:0 * n #2 } N r:60:32:U32 M p:36:0 0 0 #4 { L b:0:0 * n #1 } N r:60:40:U32 M p:44:0 0 0 #4 { L b:0:0 * n #4 } N r:60:48:U32 M p:52:0 0 0 #4 { L b:0:0 * n #168 } N r:60:56:U32 M p:60:0 0 0 #4 { L b:0:0 * n #54 } N r:60:64:U32 M p:68:0 0 0 #4 { L b:0:0 * n #40 }
sunflare_t T 61 S { L p:0:0 #96 } A 9 1 4 p:4:0 A 9 1 4 p:8:0
GfxWorldDpvsStatic T 62 S { L p:0:0 #116 } P 1 N r:62:40:U32 M p:48:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:40:U32 M p:52:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:40:U32 M p:56:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:44:U32 M p:60:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:44:U32 M p:64:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:44:U32 M p:68:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:40:U32 M p:72:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:44:U32 M p:76:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:44:U32 M p:100:0 0 0 #128 { L b:0:0 * n #1 } O P 1 N r:62:44:U32 M p:104:0 0 0 #128 { L b:0:0 * n #1 } O N r:62:40:U32 M p:108:0 0 0 #128 { L b:0:0 * n #1 } N r:62:4:U32 M p:80:0 0 0 #2 { L b:0:0 * n #2 } N r:62:0:U32 M p:84:0 0 0 #4 { L b:0:0 * n #36 } N r:65:16:I32 M p:88:0 0 0 #16 { L b:0:0 * n #80 F { C 130 b:0:80 0 } } N r:62:0:U32 M p:92:0 0 0 #4 { L b:0:0 * n #152 F { C 132 b:0:152 0 } } P 1 N r:62:4:U32 M p:96:0 0 0 #4 { L b:0:0 * n #8 } O
GfxWorldDpvsDynamic T 63 S { L p:0:0 #52 } P 1 N * r:63:0:U32 r:65:372:I32 M p:16:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * r:63:4:U32 r:65:372:I32 M p:20:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * #32 r:63:0:U32 M p:24:0 0 0 #16 { L b:0:0 * n #1 } O P 1 N * #32 r:63:0:U32 M p:28:0 0 0 #16 { L b:0:0 * n #1 } O P 1 N * #32 r:63:0:U32 M p:32:0 0 0 #16 { L b:0:0 * n #1 } O P 1 N * #32 r:63:4:U32 M p:36:0 0 0 #16 { L b:0:0 * n #1 } O P 1 N * #32 r:63:4:U32 M p:40:0 0 0 #16 { L b:0:0 * n #1 } O P 1 N * #32 r:63:4:U32 M p:44:0 0 0 #16 { L b:0:0 * n #1 } O
GfxWaterBuffer T 64 S { L p:0:0 #8 } N / r:64:0:U32 #16 M p:4:0 0 0 #4 { L b:0:0 * n #16 }
GfxWorld T 65 S { L p:0:0 #1028 } P 5 X p:0:0 X p:4:0 C 32 p:20:0 0 X p:36:0 N #1 M p:256:0 1 0 #16 { C 122 b:0:0 1 } N r:65:268:U32 M p:272:0 0 0 #4 { L b:0:0 * n #32 } N r:65:276:U32 M p:280:0 0 0 #4 { L b:0:0 * n #16 } N r:65:284:U32 M p:288:0 0 0 #4 { L b:0:0 * n #16 } N r:65:292:U32 M p:296:0 0 0 #4 { L b:0:0 * n #24 } N r:65:300:U32 M p:304:0 0 0 #4 { L b:0:0 * n #16 } N r:65:308:U32 M p:312:0 0 0 #4 { L b:0:0 * n #100 } N r:65:316:U32 M p:320:0 0 0 #4 { L b:0:0 * n #16 } N r:65:324:U32 M p:328:0 0 0 #4 { L b:0:0 * n #48 } N r:65:332:U32 M p:336:0 0 0 #4 { L b:0:0 * n #16 } N r:65:340:U32 M p:344:0 0 0 #4 { L b:0:0 * n #36 } N r:65:348:U32 M p:352:0 0 0 #4 { L b:0:0 * n #16 } C 33 p:372:0 0 N r:65:372:I32 M p:392:0 0 0 #4 { L b:0:0 * n #48 F { C 123 b:0:48 0 } } C 36 p:396:0 0 C 37 p:464:0 0 N r:65:536:I32 M p:540:0 0 0 #16 { L b:0:0 * n #64 } N r:65:572:I32 M p:576:0 0 0 #4 { L b:0:0 * n #8 F { C 126 b:0:8 0 } } C 38 p:580:0 0 A 18 1 4 p:740:0 P 1 N * r:65:372:I32 / + r:65:372:I32 #31 #32 M p:744:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N r:65:908:U32 M p:748:0 0 0 #4 { L b:0:0 * n #8 } O P 1 N r:65:912:U32 M p:752:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * - - r:65:264:U32 r:65:260:U32 #1 #8192 M p:756:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * r:65:908:U32 - - r:65:264:U32 r:65:260:U32 #1 M p:760:0 0 0 #4 { L b:0:0 * n #4 } O P 1 N * r:65:912:U32 - - r:65:264:U32 r:65:260:U32 #1 M p:764:0 0 0 #4 { L b:0:0 * n #4 } O N r:65:768:U32 M p:772:0 0 0 #16 { L b:0:0 * n #96 F { C 127 b:0:96 0 } } N r:65:264:U32 M p:776:0 0 0 #4 { L b:0:0 * n #12 F { C 128 b:0:12 0 } } N r:65:264:U32 M p:780:0 0 0 #4 { L b:0:0 * n #8 F { C 129 b:0:8 0 } } C 39 p:784:0 0 C 40 p:900:0 0 N #2 F { C 41 p:956:8 0 } A 9 1 4 p:972:0 A 9 1 4 p:976:0 A 9 1 4 p:980:0 A 9 1 4 p:984:0 N r:65:988:U32 M p:992:0 0 0 #4 { L b:0:0 * n #68 } N r:65:996:U32 M p:1000:0 0 0 #4 { L b:0:0 * n #24 } N r:65:1004:U32 M p:1012:0 0 0 #4 { L b:0:0 * n #56 } N r:65:1008:U32 M p:1016:0 0 0 #4 { L b:0:0 * n #32 } O
GfxLightImage T 66 S { L p:0:0 #8 } A 18 1 4 p:0:0
GfxLightDef T 67 S { L p:0:0 #16 } P 5 X p:0:0 C 43 p:4:0 0 O
Font_s T 68 S { L p:0:0 #36 } P 5 X p:0:0 A 9 1 4 p:20:0 A 9 1 4 p:24:0 N r:68:12:I32 M p:28:0 1 0 #4 { L b:0:0 * n #24 } N r:68:16:I32 M p:32:0 1 0 #4 { L b:0:0 * n #8 } O
FontIcon T 69 S { L p:0:0 #20 } P 5 X p:0:0 N r:69:4:U32 M p:12:0 1 0 #4 { L b:0:0 * n #24 F { C 134 b:0:24 0 } } N r:69:8:U32 M p:16:0 1 0 #4 { L b:0:0 * n #8 } O
MenuList T 70 S { L p:0:0 #12 } P 5 X p:0:0 N r:70:4:I32 M p:8:0 0 0 #4 { L b:0:0 * n #4 F { A 50 1 8 b:0:4 } } O
windowDef_t T 72 S { L p:0:0 #164 } X p:0:0 X p:52:0 A 9 1 4 p:160:0
ExpressionStatement T 73 S { L p:0:0 #16 } X p:0:0 N r:73:8:I32 M p:12:0 1 0 #4 { L b:0:0 * n #12 F { C 140 b:0:12 0 } }
menuDef_t T 74 S { L p:0:0 #400 } P 5 C 48 p:0:0 0 X p:164:0 N #1 M p:268:0 0 0 #4 { C 135 b:0:0 1 } N #1 M p:272:0 0 0 #4 { C 136 b:0:0 1 } C 49 p:276:0 0 X p:312:0 X p:316:0 C 49 p:360:0 0 C 49 p:376:0 0 N r:74:176:I32 M p:392:0 0 0 #4 { L b:0:0 * n #4 F { E b:0:4 0 #8 { C 142 e:0:0 1 } } } O
LocalizeEntry T 75 S { L p:0:0 #8 } P 5 X p:0:0 X p:4:0 O
WeaponAttachment T 76 S { L p:0:0 #284 } P 5 X p:0:0 X p:4:0 O
WeaponAttachmentUnique T 77 S { L p:0:0 #424 } P 5 X p:0:0 X p:20:0 X p:28:0 N #32 M p:36:0 1 0 #2 { L b:0:0 * n #2 } A 7 1 4 p:40:0 A 7 1 4 p:44:0 A 7 1 4 p:48:0 A 7 1 4 p:52:0 A 7 1 4 p:56:0 X p:60:0 X p:64:0 A 54 1 4 p:164:0 A 9 1 4 p:196:0 A 9 1 4 p:200:0 N #88 M p:232:0 1 0 #4 { L b:0:0 * n #4 Y b:0:0 n } N #21 M p:248:0 1 0 #4 { L b:0:0 * n #4 } X p:256:0 X p:260:0 X p:264:0 X p:268:0 X p:272:0 X p:276:0 X p:280:0 X p:284:0 X p:288:0 X p:292:0 X p:296:0 X p:300:0 X p:304:0 X p:308:0 A 56 1 4 p:316:0 A 56 1 4 p:320:0 A 83 1 4 p:324:0 A 83 1 4 p:328:0 O
WeaponCamo T 79 S { L p:0:0 #28 } P 5 X p:0:0 A 18 1 4 p:4:0 A 18 1 4 p:8:0 N r:79:16:U32 M p:12:0 0 0 #4 { L b:0:0 * n #20 F { C 145 b:0:20 0 } } N r:79:24:U32 M p:20:0 0 0 #4 { L b:0:0 * n #8 F { C 146 b:0:8 0 } } O
SndDriverGlobals T 80 S { L p:0:0 #68 } P 5 X p:0:0 N r:80:4:U32 M p:8:0 0 0 #4 { L b:0:0 * n #80 } N r:80:12:U32 M p:16:0 0 0 #4 { L b:0:0 * n #100 } N r:80:20:U32 M p:24:0 0 0 #4 { L b:0:0 * n #60 } N r:80:28:U32 M p:32:0 0 0 #4 { L b:0:0 * n #36 } N r:80:36:U32 M p:40:0 0 0 #4 { L b:0:0 * n #36 } N r:80:44:U32 M p:48:0 0 0 #4 { L b:0:0 * n #240 } N r:80:52:U32 M p:56:0 0 0 #4 { L b:0:0 * n #60 } N r:80:60:U32 M p:64:0 0 0 #4 { L b:0:0 * n #100 } O
FxEffectDef T 82 S { L p:0:0 #76 } P 5 X p:0:0 N + + r:82:8:I16 r:82:10:I16 r:82:12:I16 M p:28:0 0 0 #4 { L b:0:0 * n #292 F { C 152 b:0:292 0 } } O
FxImpactTable T 83 S { L p:0:0 #8 } P 5 X p:0:0 N #21 M p:4:0 0 0 #4 { L b:0:0 * n #144 F { C 153 b:0:144 0 } } O
RawFile T 84 S { L p:0:0 #12 } P 5 X p:0:0 N + r:84:4:I32 #1 M p:8:0 0 0 #16 { L b:0:0 * n #1 } O
StringTable T 85 S { L p:0:0 #20 } P 5 X p:0:0 N * r:85:4:I32 r:85:8:I32 M p:12:0 0 0 #4 { L b:0:0 * n #8 F { C 154 b:0:8 0 } } N * r:85:4:I32 r:85:8:I32 M p:16:0 0 0 #2 { L b:0:0 * n #2 } O
LeaderboardDef T 86 S { L p:0:0 #36 } P 5 X p:0:0 N r:86:8:I32 M p:24:0 0 0 #4 { L b:0:0 * n #44 F { C 155 b:0:44 0 } } O
gump_info_t T 87 S { L p:0:0 #8 } X p:0:0
overlay_info_t T 88 S { L p:0:0 #8 } X p:0:0
XGlobals T 89 S { L p:0:0 #564 } P 5 X p:0:0 I != && != >= r:89:40:I32 #0 #0 != <= r:89:40:I32 #32 #0 #0 { N r:89:40:I32 F { C 61 p:44:8 0 } } { } I != && != >= r:89:304:I32 #0 #0 != <= r:89:304:I32 #32 #0 #0 { N r:89:304:I32 F { C 62 p:308:8 0 } } { } O
ddlRoot_t T 90 S { L p:0:0 #8 } P 5 X p:0:0 N #1 M p:4:0 0 0 #4 { C 156 b:0:0 1 } O
Glasses T 91 S { L p:0:0 #56 } P 5 X p:0:0 N r:91:4:U32 M p:8:0 0 0 #4 { L b:0:0 * n #140 F { C 157 b:0:140 0 } } O
EmblemCategory T 93 S { L p:0:0 #8 } X p:0:0 X p:4:0
EmblemIconType T 94 S { L p:0:0 #8 } X p:0:0 X p:4:0
EmblemBGCategory T 95 S { L p:0:0 #8 } X p:0:0 X p:4:0
EmblemIcon T 96 S { L p:0:0 #36 } A 18 1 4 p:0:0 X p:4:0
EmblemBackground T 97 S { L p:0:0 #36 } A 9 1 4 p:0:0 X p:4:0
EmblemSet T 98 S { L p:0:0 #60 } P 5 N r:98:4:I32 M p:8:0 0 0 #4 { L b:0:0 * n #12 } N r:98:12:I32 M p:16:0 0 0 #4 { L b:0:0 * n #8 F { C 66 b:0:8 0 } } N r:98:20:I32 M p:24:0 0 0 #4 { L b:0:0 * n #8 F { C 67 b:0:8 0 } } N r:98:20:I32 M p:32:0 0 0 #4 { L b:0:0 * n #8 F { C 68 b:0:8 0 } } N r:98:20:I32 M p:40:0 0 0 #4 { L b:0:0 * n #36 F { C 69 b:0:36 0 } } N r:98:44:I32 M p:48:0 0 0 #4 { L b:0:0 * n #36 F { C 70 b:0:36 0 } } N r:98:52:I32 M p:56:0 0 0 #2 { L b:0:0 * n #2 } O
ScriptParseTree T 99 S { L p:0:0 #12 } P 5 X p:0:0 N + r:99:4:I32 #1 M p:8:0 0 0 #32 { L b:0:0 * n #1 } O
KeyValuePairs T 100 S { L p:0:0 #12 } P 5 X p:0:0 N r:100:4:U32 M p:8:0 0 0 #4 { L b:0:0 * n #12 F { C 158 b:0:12 0 } } O
VehicleParameter T 102 S { L p:0:0 #252 } X p:116:0
VehicleDriveBySound T 103 S { L p:0:0 #12 } X p:4:0
VehicleEngineSound T 104 S { L p:0:0 #28 } X p:0:0
VehicleEngine T 106 S { L p:0:0 #456 } N #5 F { C 76 p:48:28 0 } N #5 F { C 76 p:188:28 0 }
VehicleDef T 108 S { L p:0:0 #2604 } P 5 X p:0:0 X p:364:0 Y p:412:0 #4 Y p:664:0 #2 Y p:680:0 #3 X p:700:0 X p:712:0 N #4 B p:748:0 F { A 7 1 4 b:0:4 } N #4 B p:772:0 F { A 7 1 4 b:0:4 } A 7 1 4 p:804:0 A 7 1 4 p:808:0 A 7 1 4 p:812:0 A 7 1 4 p:816:0 A 56 1 4 p:824:0 N #32 B p:832:0 F { A 56 1 4 b:0:4 } A 56 1 4 p:960:0 X p:968:0 N #4 B p:972:0 F { A 56 1 4 b:0:4 } A 56 1 4 p:996:0 A 56 1 4 p:1004:0 X p:1024:0 X p:1028:0 X p:1044:0 X p:1104:0 A 9 1 4 p:1108:0 X p:1112:0 X p:1120:0 X p:1128:0 X p:1136:0 X p:1144:0 X p:1152:0 X p:1160:0 X p:1168:0 X p:1176:0 X p:1184:0 X p:1192:0 C 74 p:1340:0 0 N #40 F { C 75 p:1600:12 0 } C 77 p:2088:0 0 X p:2576:0 O
MemoryBlockData T 109 S { L p:0:0 #4 } I != r:110:4:U8 #0 { P 1 N r:110:8:U32 M p:0:0 0 0 r:110:12:U32 { L b:0:0 * n #1 } O } { I != r:110:5:U8 #0 { P 2 N r:110:8:U32 M p:0:0 0 0 r:110:12:U32 { L b:0:0 * n #1 } O } { I != r:110:6:U8 #0 { P 7 N r:110:8:U32 M p:0:0 0 0 r:110:12:U32 { L b:0:0 * n #1 } O } { } } }
MemoryBlock T 110 S { L p:0:0 #20 } P 5 X p:0:0 C 79 p:16:0 0 O
cmodel_t2 T 111 S { L p:0:0 #76 } N #1 M p:28:0 1 0 #4 { C 23 b:0:0 1 }
AddonMapEnts T 112 S { L p:0:0 #52 } P 5 X p:0:0 N r:112:8:I32 M p:4:0 0 0 #1 { L b:0:0 * n #1 } C 30 p:12:0 0 N #1 M p:36:0 1 0 #4 { C 23 b:0:0 1 } N r:112:40:U32 M p:44:0 0 0 #4 { L b:0:0 * n #76 F { C 81 b:0:76 0 } } N r:112:40:U32 M p:48:0 0 0 #16 { L b:0:0 * n #64 } O
TracerDef T 113 S { L p:0:0 #128 } P 5 X p:0:0 A 9 1 4 p:8:0 O
SkinnedVertsDef T 114 S { L p:0:0 #8 } P 5 X p:0:0 O
Qdb T 115 S { L p:0:0 #12 } P 5 X p:0:0 N + r:115:4:I32 #1 M p:8:0 0 0 #32 { L b:0:0 * n #1 } O
Slug T 116 S { L p:0:0 #12 } P 5 X p:0:0 N + r:116:4:I32 #1 M p:8:0 0 0 #32 { L b:0:0 * n #1 } O
FootstepTableDef T 117 S { L p:0:0 #900 } P 5 X p:0:0 O
FootstepFXTableDef T 118 S { L p:0:0 #132 } P 5 X p:0:0 N #32 B p:4:0 F { A 56 1 4 b:0:4 } O
ZBarrierBoard T 119 S { L p:0:0 #80 } A 7 1 4 p:0:0 A 7 1 4 p:4:0 A 7 1 4 p:8:0 X p:12:0 X p:16:0 A 56 1 4 p:20:0 A 56 1 4 p:24:0
ZBarrierDef T 120 S { L p:0:0 #560 } P 5 X p:0:0 N #6 F { C 89 p:80:80 0 } O
XModelPiece T 121 S { L p:0:0 #16 } A 7 1 4 p:0:0
DestructibleStage T 122 S { L p:0:0 #48 } A 56 1 4 p:16:0 X p:20:0 X p:24:0 X p:28:0 N #3 B p:32:0 F { A 7 1 4 b:0:4 } A 1 1 4 p:44:0
DestructiblePiece T 123 S { L p:0:0 #312 } N #5 F { C 92 p:0:48 0 } A 3 1 4 p:268:0 X p:276:0 A 56 1 4 p:280:0 X p:284:0
XAnimNotifyInfo T 124 S { L p:0:0 #8 }
XAnimDeltaPart T 125 S { L p:0:0 #12 } N #1 M p:0:0 0 0 #4 { C 163 b:0:0 1 } N #1 M p:4:0 0 0 #4 { C 167 b:0:0 1 } N #1 M p:8:0 0 0 #4 { C 171 b:0:0 1 }
XSurfaceVertexInfo T 127 S { L p:0:0 #16 } N + + + r:127:0:I16 * #3 r:127:2:I16 * #5 r:127:4:I16 * #7 r:127:6:I16 M p:8:0 1 0 #2 { L b:0:0 * n #2 } N + + + r:127:0:I16 r:127:2:I16 r:127:4:I16 r:127:6:I16 M p:12:0 1 0 #4 { L b:0:0 * n #4 }
XSurface T 129 S { L p:0:0 #80 } C 96 p:16:0 0 I != == & r:129:2:U16 #1 #0 #0 { N r:129:4:U16 M p:32:0 1 0 #16 { L b:0:0 * n #32 } } { } N r:129:1:U8 M p:40:0 1 0 #4 { L b:0:0 * n #12 F { C 172 b:0:12 0 } } N r:129:6:U16 M p:12:0 1 0 #16 { L b:0:0 * n #6 }
XModelCollSurf_s T 130 S { L p:0:0 #44 } N r:130:4:I32 M p:0:0 0 0 #4 { L b:0:0 * n #48 }
Collmap T 132 S { L p:0:0 #4 } N #1 M p:0:0 0 0 #4 { C 173 b:0:0 1 }
MaterialTextureDef T 134 S { L p:0:0 #16 } A 18 1 4 p:12:0
MaterialPass T 140 S { L p:0:0 #24 } N #1 M p:4:0 1 0 #4 { C 15 b:0:0 1 } N #1 M p:0:0 1 0 #4 { L b:0:0 * n #116 } N #1 M p:8:0 1 0 #4 { C 12 b:0:0 1 } N + + r:140:12:U8 r:140:13:U8 r:140:14:U8 M p:20:0 0 0 #4 { L b:0:0 * n #12 F { C 175 b:0:12 0 } }
MaterialTechnique T 141 S { L p:0:0 #8 } N r:141:6:U16 L p:8:0 * n #24 F { C 101 p:8:24 0 } X p:0:0
GfxImageLoadDef T 142 S { L p:0:0 #12 } N r:142:8:I32 L p:12:0 * n #1
SndAliasList T 143 S { L p:0:0 #20 } X p:0:0 N r:143:12:I32 M p:8:0 1 0 #4 { L b:0:0 * n #96 F { C 176 b:0:96 0 } }
SndDuck T 146 S { L p:0:0 #76 } N #32 M p:64:0 0 0 #16 { L b:0:0 * n #4 } N #32 M p:68:0 0 0 #16 { L b:0:0 * n #4 }
ClipMaterial T 150 S { L p:0:0 #12 } X p:0:0
cbrushside_t T 151 S { L p:0:0 #12 } N #1 M p:0:0 1 0 #4 { L b:0:0 * n #20 }
cLeafBrushNodeLeaf_t T 152 S { L p:0:0 #4 } N r:155:2:I16 M p:0:0 1 0 #2 { L b:0:0 * n #2 }
cLeafBrushNodeData_t T 154 S { L p:0:0 #12 } I != > r:155:2:I16 #0 #0 { C 108 p:0:0 0 } { }
cLeafBrushNode_s T 155 S { L p:0:0 #20 } C 109 p:8:0 0
cbrush_t T 156 S { L p:0:0 #96 } N #1 M p:32:0 1 0 #4 { C 107 b:0:0 1 } N #1 M p:88:0 1 0 #4 { L b:0:0 * n #12 }
cStaticModel_s T 159 S { L p:0:0 #84 } A 7 1 4 p:4:0
cNode_t T 160 S { L p:0:0 #8 } N #1 M p:0:0 1 0 #4 { L b:0:0 * n #20 }
DynEntityDef T 165 S { L p:0:0 #84 } A 7 1 4 p:32:0 A 7 1 4 p:36:0 A 56 1 4 p:44:0 N #1 M p:52:0 1 0 #4 { C 0 b:0:0 1 } A 1 1 4 p:56:0
rope_t T 174 S { L p:0:0 #3188 } A 9 1 4 p:3144:0
ComPrimaryLight T 175 S { L p:0:0 #196 } X p:192:0
pathnode_constant_t T 176 S { L p:0:0 #68 } N r:176:60:U16 M p:64:0 0 0 #4 { L b:0:0 * n #16 }
pathnode_t T 181 S { L p:0:0 #144 } C 117 p:0:0 0
pathnode_tree_nodes_t T 183 S { L p:0:0 #8 } N r:183:0:I32 M p:4:0 0 0 #2 { L b:0:0 * n #2 }
pathnode_tree_info_t T 184 S { L p:0:0 #8 } I != < r:185:0:I32 #0 #0 { C 119 p:0:0 0 } { N #2 B p:0:0 F { E b:0:4 1 #4 { C 121 e:0:0 1 } } }
pathnode_tree_t T 185 S { L p:0:0 #16 } C 120 p:8:0 0
GfxLight T 192 S { L p:0:0 #352 } A 44 1 4 p:336:0
GfxCell T 200 S { L p:0:0 #48 } N r:200:24:I32 M p:28:0 0 0 #4 { L b:0:0 * n #40 F { C 177 b:0:40 0 } } N r:200:32:I32 M p:36:0 0 0 #4 { L b:0:0 * n #92 F { C 178 b:0:92 0 } } N r:200:40:I8 M p:44:0 0 0 #1 { L b:0:0 * n #1 }
GfxReflectionProbe T 202 S { L p:0:0 #76 } A 18 1 4 p:60:0 N r:202:68:U32 M p:64:0 0 0 #4 { L b:0:0 * n #96 }
GfxLightmapArray T 203 S { L p:0:0 #8 } A 18 1 4 p:0:0 A 18 1 4 p:4:0
MaterialMemory T 210 S { L p:0:0 #8 } A 9 1 4 p:0:0
SSkinInstance T 219 S { L p:0:0 #96 } N #1 M p:64:0 1 0 #4 { C 179 b:0:0 1 } N #1 M p:68:0 1 0 #4 { C 180 b:0:0 1 } N #1 M p:72:0 1 0 #4 { C 181 b:0:0 1 } N t:219:68:0:I32 M p:76:0 0 0 #4 { L b:0:0 * n #16 }
GfxShadowGeometry T 220 S { L p:0:0 #12 } N r:220:0:U16 M p:4:0 0 0 #2 { L b:0:0 * n #2 } N r:220:2:U16 M p:8:0 0 0 #2 { L b:0:0 * n #2 }
GfxLightRegion T 221 S { L p:0:0 #8 } N r:221:0:U32 M p:4:0 0 0 #4 { L b:0:0 * n #80 F { C 182 b:0:80 0 } }
GfxSurface T 224 S { L p:0:0 #80 } A 9 1 4 p:48:0
GfxStaticModelLmapVertexInfo T 227 S { L p:0:0 #12 } N r:227:8:U16 M p:0:0 0 0 #4 { L b:0:0 * n #4 }
GfxStaticModelDrawInst T 228 S { L p:0:0 #152 } A 7 1 4 p:56:0 N #4 F { C 131 p:104:12 0 }
FontIconName T 235 S { L p:0:0 #8 } X p:0:0
FontIconEntry T 236 S { L p:0:0 #24 } C 133 p:0:0 0 A 9 1 4 p:8:0
GenericEventHandler T 238 S { L p:0:0 #12 } X p:0:0 N #1 M p:4:0 0 0 #4 { C 183 b:0:0 1 } N #1 M p:8:0 0 0 #4 { C 135 b:0:0 1 }
ItemKeyHandler T 239 S { L p:0:0 #12 } N #1 M p:4:0 0 0 #4 { C 183 b:0:0 1 } N #1 M p:8:0 0 0 #4 { C 136 b:0:0 1 }
operandInternalDataUnion T 240 S { L p:0:0 #4 } I != == r:241:0:I32 #2 #0 { X p:0:0 } { }
Operand T 241 S { L p:0:0 #8 } C 137 p:4:0 0
expressionRpnDataUnion T 242 S { L p:0:0 #8 } I != == r:243:0:I32 #0 #0 { C 138 p:0:0 0 } { }
expressionRpn T 243 S { L p:0:0 #12 } C 139 p:4:0 0
itemDefData_t T 244 S { L p:0:0 #4 } I != || != || != || != || != || != || != || != || != || != || != || != || != || != || != || != || != == r:245:164:I32 #1 #0 != == r:245:164:I32 #3 #0 #0 != == r:245:164:I32 #4 #0 #0 != == r:245:164:I32 #5 #0 #0 != == r:245:164:I32 #7 #0 #0 != == r:245:164:I32 #8 #0 #0 != == r:245:164:I32 #9 #0 #0 != == r:245:164:I32 #10 #0 #0 != == r:245:164:I32 #11 #0 #0 != == r:245:164:I32 #12 #0 #0 != == r:245:164:I32 #13 #0 #0 != == r:245:164:I32 #14 #0 #0 != == r:245:164:I32 #15 #0 #0 != == r:245:164:I32 #16 #0 #0 != == r:245:164:I32 #18 #0 #0 != == r:245:164:I32 #20 #0 #0 != == r:245:164:I32 #22 #0 #0 { N #1 M p:0:0 0 0 #4 { C 185 b:0:0 1 } } { I != == r:245:164:I32 #2 #0 { N #1 M p:0:0 0 0 #4 { C 186 b:0:0 1 } } { I != || != == r:245:164:I32 #19 #0 != == r:245:164:I32 #21 #0 #0 { N #1 M p:0:0 0 0 #4 { C 188 b:0:0 1 } } { I != == r:245:164:I32 #6 #0 { N #1 M p:0:0 0 0 #4 { C 189 b:0:0 1 } } { } } } }
itemDef_s T 245 S { L p:0:0 #272 } C 48 p:0:0 0 X p:176:0 X p:180:0 X p:184:0 X p:188:0 C 141 p:196:0 0 N #1 M p:204:0 0 0 #4 { C 190 b:0:0 1 } C 49 p:208:0 0 C 49 p:240:0 0 N #1 M p:260:0 0 0 #4 { C 135 b:0:0 1 } N #1 M p:264:0 0 0 #4 { C 192 b:0:0 1 }
WeaponDef T 246 S { L p:0:0 #2448 } X p:0:0 N #16 M p:4:0 1 0 #4 { L b:0:0 * n #4 F { A 7 1 4 b:0:4 } } A 7 1 4 p:8:0 X p:12:0 N #20 M p:16:0 1 0 #2 { L b:0:0 * n #2 } N #20 M p:20:0 1 0 #2 { L b:0:0 * n #2 } X p:64:0 A 56 1 4 p:108:0 A 56 1 4 p:112:0 A 56 1 4 p:116:0 X p:148:0 X p:152:0 X p:156:0 X p:160:0 X p:164:0 X p:168:0 X p:172:0 X p:176:0 X p:180:0 X p:184:0 X p:188:0 X p:192:0 X p:196:0 X p:200:0 X p:204:0 X p:208:0 X p:212:0 X p:216:0 X p:220:0 X p:224:0 X p:228:0 X p:232:0 X p:236:0 X p:240:0 X p:244:0 X p:248:0 X p:252:0 X p:256:0 X p:260:0 X p:264:0 X p:268:0 X p:272:0 X p:276:0 X p:280:0 X p:284:0 X p:288:0 X p:292:0 X p:296:0 X p:300:0 X p:304:0 X p:308:0 X p:312:0 X p:316:0 X p:320:0 X p:324:0 X p:328:0 X p:332:0 X p:336:0 X p:340:0 X p:344:0 X p:348:0 X p:352:0 X p:356:0 X p:360:0 X p:364:0 X p:368:0 X p:372:0 X p:376:0 X p:380:0 X p:384:0 X p:388:0 X p:392:0 X p:396:0 X p:400:0 X p:404:0 X p:408:0 X p:412:0 X p:416:0 X p:420:0 X p:424:0 X p:428:0 X p:432:0 N #32 M p:436:0 1 0 #4 { L b:0:0 * n #4 Y b:0:0 n } X p:440:0 X p:444:0 X p:448:0 A 56 1 4 p:464:0 A 56 1 4 p:468:0 A 56 1 4 p:472:0 A 56 1 4 p:476:0 A 9 1 4 p:528:0 A 9 1 4 p:532:0 N #16 M p:916:0 1 0 #4 { L b:0:0 * n #4 F { A 7 1 4 b:0:4 } } A 7 1 4 p:920:0 A 7 1 4 p:924:0 A 7 1 4 p:928:0 A 7 1 4 p:932:0 A 9 1 4 p:936:0 A 9 1 4 p:940:0 A 9 1 4 p:956:0 X p:980:0 X p:1100:0 X p:1104:0 X p:1108:0 X p:1112:0 X p:1116:0 X p:1120:0 X p:1388:0 A 9 1 4 p:1632:0 A 9 1 4 p:948:0 X p:1652:0 X p:1656:0 A 7 1 4 p:1768:0 A 56 1 4 p:1776:0 A 56 1 4 p:1784:0 A 56 1 4 p:1792:0 A 56 1 4 p:1800:0 A 56 1 4 p:1808:0 A 56 1 4 p:1816:0 X p:1820:0 X p:1824:0 X p:1828:0 X p:1832:0 N #32 M p:1880:0 1 0 #4 { L b:0:0 * n #4 } N #32 M p:1884:0 1 0 #4 { L b:0:0 * n #4 } A 56 1 4 p:1888:0 A 56 1 4 p:1916:0 X p:1920:0 X p:2124:0 N r:246:2148:I32 M p:2132:0 1 0 #4 { L b:0:0 * n #8 } N r:246:2148:I32 M p:2140:0 1 0 #4 { L b:0:0 * n #8 } X p:2128:0 N r:246:2152:I32 M p:2136:0 1 0 #4 { L b:0:0 * n #8 } N r:246:2152:I32 M p:2144:0 1 0 #4 { L b:0:0 * n #8 } X p:2236:0 X p:2240:0 X p:2284:0 N #21 M p:2300:0 1 0 #4 { L b:0:0 * n #4 } X p:2304:0 X p:2308:0 X p:2312:0 X p:2316:0 A 83 1 4 p:2320:0 A 83 1 4 p:2324:0 X p:2356:0 X p:2360:0 N #1 M p:2364:0 1 0 #4 { C 193 b:0:0 1 } N #1 M p:2368:0 1 0 #4 { C 193 b:0:0 1 } A 56 1 4 p:2372:0 A 56 1 4 p:2376:0 A 56 1 4 p:2404:0 A 56 1 4 p:2408:0 A 56 1 4 p:2412:0 X p:2416:0 A 54 1 4 p:2420:0
WeaponVariantDef T 247 S { L p:0:0 #716 } P 5 X p:0:0 N #1 M p:8:0 1 0 #4 { C 143 b:0:0 1 } X p:12:0 X p:16:0 X p:20:0 N #63 M p:24:0 1 0 #4 { L b:0:0 * n #4 F { A 52 1 4 b:0:4 } } N #95 M p:28:0 1 0 #4 { L b:0:0 * n #4 F { A 53 1 4 b:0:4 } } N #88 M p:32:0 1 0 #4 { L b:0:0 * n #4 Y b:0:0 n } N #32 M p:36:0 1 0 #2 { L b:0:0 * n #2 } N #8 M p:40:0 1 0 #4 { L b:0:0 * n #4 F { A 7 1 4 b:0:4 } } N #8 M p:44:0 1 0 #4 { L b:0:0 * n #4 F { A 7 1 4 b:0:4 } } N #8 M p:48:0 1 0 #4 { L b:0:0 * n #4 Y b:0:0 n } N #8 M p:52:0 1 0 #4 { L b:0:0 * n #4 Y b:0:0 n } X p:508:0 X p:512:0 X p:520:0 A 9 1 4 p:596:0 A 9 1 4 p:600:0 A 9 1 4 p:604:0 O
WeaponCamoSet T 249 S { L p:0:0 #20 } A 18 1 4 p:0:0 A 18 1 4 p:4:0
WeaponCamoMaterialSet T 250 S { L p:0:0 #8 } N r:250:0:U32 M p:4:0 0 0 #4 { L b:0:0 * n #44 F { C 194 b:0:44 0 } }
FxEffectDefRef T 264 S { L p:0:0 #4 } X p:0:0
FxElemVisuals T 265 S { L p:0:0 #4 } I != || != || != || != || != || != || != == r:271:184:U8 #0 #0 != == r:271:184:U8 #1 #0 #0 != == r:271:184:U8 #2 #0 #0 != == r:271:184:U8 #3 #0 #0 != == r:271:184:U8 #4 #0 #0 != == r:271:184:U8 #5 #0 #0 != == r:271:184:U8 #6 #0 #0 { A 9 1 4 p:0:0 } { I != == r:271:184:U8 #7 #0 { A 7 1 4 p:0:0 } { I != == r:271:184:U8 #12 #0 { C 147 p:0:0 0 } { I != == r:271:184:U8 #10 #0 { X p:0:0 } { I != == r:271:184:U8 #9 #0 { A 44 1 4 p:0:0 } { } } } } }
FxElemDefVisuals T 266 S { L p:0:0 #4 } I != == r:271:184:U8 #11 #0 { N r:271:185:I8 M p:0:0 0 0 #4 { L b:0:0 * n #8 F { C 195 b:0:8 0 } } } { I != > r:271:185:I8 #1 #0 { N r:271:185:I8 M p:0:0 0 0 #4 { L b:0:0 * n #4 F { C 148 b:0:4 0 } } } { C 148 p:0:0 0 } }
FxElemExtendedDefPtr T 267 S { L p:0:0 #4 } I != == r:271:184:U8 #5 #0 { N #1 M p:0:0 0 0 #4 { C 196 b:0:0 1 } } { I != == r:271:184:U8 #9 #0 { N #1 M p:0:0 0 0 #4 { L b:0:0 * n #12 } } { N #1 M p:0:0 0 0 #1 { L b:0:0 * n #1 } } }
FxElemSpawnSound T 270 S { L p:0:0 #4 } X p:0:0
FxElemDef T 271 S { L p:0:0 #292 } N + r:271:186:I8 #1 M p:188:0 0 0 #4 { L b:0:0 * n #96 } N + r:271:187:I8 #1 M p:192:0 0 0 #4 { L b:0:0 * n #48 } C 149 p:196:0 0 C 147 p:224:0 0 C 147 p:228:0 0 C 147 p:232:0 0 C 147 p:252:0 0 C 150 p:256:0 0 C 151 p:280:0 0
FxImpactEntry T 272 S { L p:0:0 #144 } N #32 B p:0:0 F { A 56 1 4 b:0:4 } N #4 B p:128:0 F { A 56 1 4 b:0:4 }
StringTableCell T 273 S { L p:0:0 #8 } X p:0:0
LbColumnDef T 274 S { L p:0:0 #44 } X p:0:0 X p:16:0 X p:32:0
ddlDef_t T 275 S { L p:0:0 #28 } N r:275:12:I32 M p:8:0 0 0 #4 { L b:0:0 * n #20 F { C 197 b:0:20 0 } } N r:275:20:I32 M p:16:0 0 0 #4 { L b:0:0 * n #16 F { C 198 b:0:16 0 } } N #1 M p:24:0 0 0 #4 { C 156 b:0:0 1 }
Glass T 276 S { L p:0:0 #140 } N #1 M p:16:0 1 0 #4 { C 199 b:0:0 1 } N r:276:77:I8 M p:80:0 0 0 #4 { L b:0:0 * n #8 }
KeyValuePair T 277 S { L p:0:0 #12 } X p:8:0
XAnimDynamicFrames T 280 S { L p:0:0 #4 } I != r:284:2:U8 #0 { N + r:284:0:U16 #1 M p:0:0 0 0 #1 { L b:0:0 * n #3 } } { N + r:284:0:U16 #1 M p:0:0 0 0 #4 { L b:0:0 * n #6 } }
XAnimDynamicIndicesTrans T 281 I != < r:15:14:U16 #256 #0 { N + r:284:0:U16 #1 L p:0:0 * n #1 } { N + r:284:0:U16 #1 L p:0:0 * n #2 }
XAnimPartTransFrames T 282 S { L p:0:0 #28 } C 160 p:28:0 1 C 159 p:24:0 0
XAnimPartTransData T 283 I != > r:284:0:U16 #0 #0 { C 161 p:0:0 1 } { L p:0:0 #12 }
XAnimPartTrans T 284 S { L p:0:0 #4 } C 162 p:4:0 1
XAnimDynamicIndicesQuat2 T 286 I != < r:15:14:U16 #256 #0 { N + r:289:0:U16 #1 L p:0:0 * n #1 } { N + r:289:0:U16 #1 L p:0:0 * n #2 }
XAnimDeltaPartQuatDataFrames2 T 287 S { L p:0:0 #4 } C 164 p:4:0 1 N + r:289:0:U16 #1 M p:0:0 0 0 #4 { L b:0:0 * n #4 }
XAnimDeltaPartQuatData2 T 288 I != > r:289:0:U16 #0 #0 { C 165 p:0:0 1 } { L p:0:0 #4 }
XAnimDeltaPartQuat2 T 289 S { L p:0:0 #4 } C 166 p:4:0 1
XAnimDynamicIndicesQuat T 291 I != < r:15:14:U16 #256 #0 { N + r:294:0:U16 #1 L p:0:0 * n #1 } { N + r:294:0:U16 #1 L p:0:0 * n #2 }
XAnimDeltaPartQuatDataFrames T 292 S { L p:0:0 #4 } C 168 p:4:0 1 N + r:294:0:U16 #1 M p:0:0 0 0 #4 { L b:0:0 * n #8 }
XAnimDeltaPartQuatData T 293 I != > r:294:0:U16 #0 #0 { C 169 p:0:0 1 } { L p:0:0 #8 }
XAnimDeltaPartQuat T 294 S { L p:0:0 #4 } C 170 p:4:0 1
XRigidVertList T 299 S { L p:0:0 #12 } N #1 M p:8:0 1 0 #4 { C 200 b:0:0 1 }
PhysGeomList T 301 S { L p:0:0 #12 } N r:301:0:U32 M p:4:0 0 0 #16 { L b:0:0 * n #68 F { C 201 b:0:68 0 } }
MaterialArgumentDef T 309 S { L p:0:0 #4 } I != || != == r:310:0:U16 #1 #0 != == r:310:0:U16 #7 #0 #0 { N #1 M p:0:0 1 0 #4 { L b:0:0 * n #16 } } { }
MaterialShaderArgument T 310 S { L p:0:0 #12 } C 174 p:8:0 0
SndAlias T 312 S { L p:0:0 #96 } X p:0:0 X p:8:0 X p:12:0 X p:20:0
GfxAabbTree T 314 S { L p:0:0 #40 } N r:314:30:U16 M p:32:0 1 0 #2 { L b:0:0 * n #2 }
GfxPortal T 317 S { L p:0:0 #92 } N #1 M p:32:0 1 0 #4 { C 123 b:0:0 1 } N r:317:40:I8 M p:36:0 0 0 #4 { L b:0:0 * n #12 }
SSkinShaders T 319 S { L p:0:0 #20 } N r:319:12:I32 M p:0:0 0 0 #128 { L b:0:0 * n #1 } N r:319:12:I32 M p:4:0 0 0 #4 { L b:0:0 * n #1 } N r:319:16:I32 M p:8:0 0 0 #4 { L b:0:0 * n #1 }
SSkinModel T 320 S { L p:0:0 #16 } N r:320:0:I32 M p:8:0 0 0 #4 { L b:0:0 * n #16 } N r:320:4:I32 M p:12:0 0 0 #2 { L b:0:0 * n #2 }
SSkinAnim T 321 S { L p:0:0 #16 } N * * #4 r:321:4:I32 r:321:8:I32 M p:12:0 0 0 #128 { L b:0:0 * n #4 }
GfxLightRegionHull T 328 S { L p:0:0 #80 } N r:328:72:U32 M p:76:0 0 0 #4 { L b:0:0 * n #20 }
GenericEventScript T 329 S { L p:0:0 #44 } N #1 M p:0:0 0 0 #4 { C 202 b:0:0 1 } C 49 p:4:0 0 X p:28:0 N #1 M p:40:0 0 0 #4 { C 183 b:0:0 1 }
textDefData_t T 338 S { L p:0:0 #4 } I != || != || != || != || != || != || != || != || != || != || != || != || != || != || != || != == r:245:164:I32 #3 #0 != == r:245:164:I32 #4 #0 #0 != == r:245:164:I32 #5 #0 #0 != == r:245:164:I32 #7 #0 #0 != == r:245:164:I32 #8 #0 #0 != == r:245:164:I32 #9 #0 #0 != == r:245:164:I32 #10 #0 #0 != == r:245:164:I32 #11 #0 #0 != == r:245:164:I32 #12 #0 #0 != == r:245:164:I32 #13 #0 #0 != == r:245:164:I32 #14 #0 #0 != == r:245:164:I32 #16 #0 #0 != == r:245:164:I32 #20 #0 #0 != == r:245:164:I32 #21 #0 #0 != == r:245:164:I32 #22 #0 #0 != == r:245:164:I32 #30 #0 #0 { N #1 M p:0:0 0 0 #4 { C 188 b:0:0 1 } } { I != == r:245:164:I32 #15 #0 { N #1 M p:0:0 0 0 #4 { L b:0:0 * n #8 } } { } }
textDef_s T 339 S { L p:0:0 #140 } X p:128:0 N #1 M p:132:0 0 0 #4 { C 203 b:0:0 1 } C 184 p:136:0 0
imageDef_s T 340 S { L p:0:0 #16 } C 49 p:0:0 0
focusDefData_t T 341 S { L p:0:0 #4 } I != == r:245:164:I32 #4 #0 { N #1 M p:0:0 0 0 #4 { C 204 b:0:0 1 } } { I != == r:245:164:I32 #10 #0 { N #1 M p:0:0 0 0 #4 { C 205 b:0:0 1 } } { I != == r:245:164:I32 #22 #0 { N #1 M p:0:0 0 0 #4 { C 206 b:0:0 1 } } { I != || != || != || != || != || != || != || != || != == r:245:164:I32 #5 #0 != == r:245:164:I32 #7 #0 #0 != == r:245:164:I32 #8 #0 #0 != == r:245:164:I32 #9 #0 #0 != == r:245:164:I32 #12 #0 #0 != == r:245:164:I32 #13 #0 #0 != == r:245:164:I32 #14 #0 #0 != == r:245:164:I32 #16 #0 #0 != == r:245:164:I32 #30 #0 #0 { N #1 M p:0:0 0 0 #4 { L b:0:0 * n #36 } } { I != == r:245:164:I32 #11 #0 { N #1 M p:0:0 0 0 #4 { C 207 b:0:0 1 } } { } } } } }
focusItemDef_s T 342 S { L p:0:0 #24 } X p:0:0 X p:4:0 X p:8:0 X p:12:0 N #1 M p:16:0 0 0 #4 { C 136 b:0:0 1 } C 187 p:20:0 0
ownerDrawDef_s T 343 S { L p:0:0 #16 } C 49 p:0:0 0
rectData_s T 344 S { L p:0:0 #64 } C 49 p:0:0 0 C 49 p:16:0 0 C 49 p:32:0 0 C 49 p:48:0 0
animParamsDef_t T 345 S { L p:0:0 #108 } X p:0:0 N #1 M p:104:0 0 0 #4 { C 135 b:0:0 1 }
UIAnimInfo T 346 S { L p:0:0 #236 } N r:346:0:I32 M p:4:0 0 0 #4 { L b:0:0 * n #4 F { E b:0:4 0 #4 { C 191 e:0:0 1 } } }
FlameTable T 347 S { L p:0:0 #484 } X p:432:0 A 9 1 4 p:436:0 A 9 1 4 p:440:0 A 9 1 4 p:444:0 A 9 1 4 p:448:0 A 9 1 4 p:452:0 A 9 1 4 p:456:0 A 9 1 4 p:460:0 A 9 1 4 p:464:0 X p:468:0 X p:472:0 X p:476:0 X p:480:0
WeaponCamoMaterial T 348 S { L p:0:0 #44 } N r:348:2:U16 M p:4:0 0 0 #4 { L b:0:0 * n #4 F { A 9 1 4 b:0:4 } } N r:348:2:U16 M p:8:0 0 0 #4 { L b:0:0 * n #4 F { A 9 1 4 b:0:4 } }
FxElemMarkVisuals T 354 S { L p:0:0 #8 } N #2 B p:0:0 F { A 9 1 4 b:0:4 }
FxTrailDef T 355 S { L p:0:0 #28 } N r:355:12:I32 M p:16:0 0 0 #4 { L b:0:0 * n #20 } N r:355:20:I32 M p:24:0 0 0 #2 { L b:0:0 * n #2 }
ddlStructDef_t T 357 S { L p:0:0 #20 } X p:0:0 N r:357:8:I32 M p:12:0 0 0 #4 { L b:0:0 * n #44 F { C 208 b:0:44 0 } } N r:357:8:I32 M p:16:0 0 0 #4 { L b:0:0 * n #8 }
ddlEnumDef_t T 358 S { L p:0:0 #16 } X p:0:0 N r:358:4:I32 M p:8:0 0 0 #4 { L b:0:0 * n #4 Y b:0:0 n } N r:358:4:I32 M p:12:0 0 0 #4 { L b:0:0 * n #8 }
GlassDef T 359 S { L p:0:0 #60 } X p:0:0 A 9 1 4 p:28:0 A 9 1 4 p:32:0 A 9 1 4 p:36:0 X p:40:0 X p:44:0 X p:48:0 A 56 1 4 p:52:0 A 56 1 4 p:56:0
XSurfaceCollisionTree T 360 S { L p:0:0 #40 } N r:360:24:U32 M p:28:0 0 0 #16 { L b:0:0 * n #16 } N r:360:32:U32 M p:36:0 0 0 #2 { L b:0:0 * n #2 }
PhysGeomInfo T 361 S { L p:0:0 #68 } N #1 M p:0:0 1 0 #16 { C 209 b:0:0 1 }
ScriptCondition T 363 S { L p:0:0 #16 } N #1 M p:12:0 0 0 #4 { C 202 b:0:0 1 }
textExp_s T 364 S { L p:0:0 #16 } C 49 p:0:0 0
listBoxDef_s T 367 S { L p:0:0 #668 } A 9 1 4 p:640:0 A 9 1 4 p:644:0 A 9 1 4 p:648:0 N r:367:660:I32 M p:656:0 0 0 #4 { L b:0:0 * n #24 F { C 210 b:0:24 0 } }
multiDef_s T 368 S { L p:0:0 #396 } Y p:0:0 #32 Y p:128:0 #32
profileMultiDef_s T 369 S { L p:0:0 #396 } Y p:0:0 #32 Y p:128:0 #32
enumDvarDef_s T 371 S { L p:0:0 #4 } X p:0:0
ddlMemberDef_t T 373 S { L p:0:0 #44 } X p:0:0
BrushWrapper T 378 S { L p:0:0 #96 } N r:378:28:U32 M p:32:0 0 0 #4 { L b:0:0 * n #12 F { C 107 b:0:12 0 } } N r:378:84:U32 M p:88:0 1 0 #4 { L b:0:0 * n #12 } N r:378:28:U32 M p:92:0 1 0 #4 { L b:0:0 * n #20 }
MenuRow T 379 S { L p:0:0 #24 } N r:367:28:I32 M p:0:0 0 0 #4 { L b:0:0 * n #12 F { C 211 b:0:12 0 } } N #32 M p:4:0 0 0 #1 { L b:0:0 * n #1 } N #32 M p:8:0 0 0 #1 { L b:0:0 * n #1 }
MenuCell T 380 S { L p:0:0 #12 } N r:380:4:I32 M p:8:0 0 0 #1 { L b:0:0 * n #1 }
""";
}
