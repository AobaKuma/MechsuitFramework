using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace Exosuit
{
    // 无人机身上的模块。原版的衣物节点只给人形，而且会读 pawn.story，所以这里自己建：
    // 图层规则同原版 DynamicPawnRenderNodeSetup_Apparel，体型固定用 Male（与龙门架假人相同）。
    public class DynamicPawnRenderNodeSetup_Drone : DynamicPawnRenderNodeSetup
    {
        public override bool HumanlikeOnly => false;

        public override IEnumerable<(PawnRenderNode node, PawnRenderNode parent)> GetDynamicNodes(Pawn pawn, PawnRenderTree tree)
        {
            if (!DroneUtility.IsDrone(pawn) || pawn.apparel == null) yield break;
            PawnRenderNode head = tree.TryGetNodeByTag(PawnRenderNodeTagDefOf.ApparelHead, out PawnRenderNode h) ? h : null;
            PawnRenderNode body = tree.TryGetNodeByTag(PawnRenderNodeTagDefOf.ApparelBody, out PawnRenderNode b) ? b : null;
            Dictionary<PawnRenderNode, int> offsets = [];
            foreach (Apparel ap in pawn.apparel.WornApparel)
            {
                if (ap.def.IsWeapon) continue;
                ApparelProperties props = ap.def.apparel;
                if (props.HasDefinedGraphicProperties)
                {
                    foreach (PawnRenderNodeProperties p in props.RenderNodeProperties)
                    {
                        if (!tree.ShouldAddNodeToTree(p)) continue;
                        PawnRenderNode node = (PawnRenderNode)Activator.CreateInstance(p.nodeClass, pawn, p, tree);
                        node.apparel = ap;
                        yield return (node, null);
                    }
                }
                if (!ApparelGraphicRecordGetter.TryGetGraphicApparel(ap, BodyTypeDefOf.Male, false, out _)) continue;

                ApparelLayerDef layer = props.LastLayer;
                bool onHead = layer == ApparelLayerDefOf.Overhead || layer == ApparelLayerDefOf.EyeCover;
                PawnRenderNode parent = null;
                if (props.parentTagDef != null && tree.TryGetNodeByTag(props.parentTagDef, out PawnRenderNode tagged))
                {
                    parent = tagged;
                    if (parent == head) onHead = true;
                    else if (parent == body) onHead = false;
                }
                parent ??= onHead ? head : body;
                if (parent == null) continue;

                int offset = offsets.TryGetValue(parent, out int o) ? o : 0;
                offsets[parent] = offset + 1;
                PawnRenderNodeProperties nodeProps = new()
                {
                    debugLabel = ap.def.defName,
                    workerClass = typeof(PawnRenderNodeWorker),
                    baseLayer = parent.Props.baseLayer + offset,
                    drawData = props.drawData,
                    parentTagDef = props.parentTagDef,
                };
                if (!onHead && props.drawData == null && !props.shellRenderedBehindHead)
                {
                    if (layer == ApparelLayerDefOf.Shell)
                    {
                        nodeProps.drawData = DrawData.NewWithData(new DrawData.RotationalData(Rot4.North, 88f));
                    }
                    else if (ap.RenderAsPack())
                    {
                        nodeProps.drawData = DrawData.NewWithData(new DrawData.RotationalData(Rot4.North, 93f), new DrawData.RotationalData(Rot4.South, -3f));
                    }
                }
                if (tree.ShouldAddNodeToTree(nodeProps)) yield return (new PawnRenderNode_DroneApparel(pawn, nodeProps, tree, ap), parent);
            }
        }
    }

    public class PawnRenderNode_DroneApparel : PawnRenderNode
    {
        // 人形身体与头部的网格都是 1.5
        private const float MeshSize = 1.5f;

        public PawnRenderNode_DroneApparel(Pawn pawn, PawnRenderNodeProperties props, PawnRenderTree tree, Apparel apparel) : base(pawn, props, tree)
        {
            this.apparel = apparel;
            meshSet = MeshSetFor(pawn);
        }

        public override GraphicMeshSet MeshSetFor(Pawn pawn) => MeshPool.GetMeshSetForSize(MeshSize, MeshSize);

        public override IEnumerable<Graphic> GraphicsFor(Pawn pawn)
        {
            if (apparel != null && ApparelGraphicRecordGetter.TryGetGraphicApparel(apparel, BodyTypeDefOf.Male, false, out ApparelGraphicRecord rec))
            {
                yield return rec.graphic;
            }
        }
    }
}
