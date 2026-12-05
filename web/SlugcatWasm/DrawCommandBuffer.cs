using System;
using System.Collections.Generic;
using System.Drawing;
using RainWorldDesktopPet.Core;
using RainWorldDesktopPet.Graphics;
using RainWorldDesktopPet.Workshop;

namespace SlugcatWasm
{
    /// <summary>
    /// Records SlugcatSpriteComposer draw calls as a flat list of numbers for the
    /// browser to replay on a 2D canvas (see web/site/src/slugcat/renderer.ts).
    ///
    /// Frame layout:  petCount, then per pet:
    ///   scale, offsetX, offsetY, commandLength, commands...
    /// Character-space point p maps to viewport CSS pixels as p * scale + offset.
    ///
    /// Commands (opcode first; colors are ARGB as a signed 32-bit integer):
    ///   1 SPRITE    atlas, fx, fy, fw, fh, x, y, rotationDeg, scaleX, scaleY, lx, ly, argb
    ///               translate(x,y) rotate scale, then draw atlas source (fx,fy,fw,fh)
    ///               at local rect (lx, ly, fw, fh), tinted (multiplied) by argb
    ///   2 TRIANGLES argb, count, count * (x1,y1,x2,y2,x3,y3)
    ///   3 POLYGON   argb, n, n * (x,y)
    ///   4 POLYLINE  argb, width, n, n * (x,y)
    ///   5 CIRCLE    argb, x, y, radius
    /// </summary>
    internal sealed class DrawCommandBuffer : ISlugcatSpriteSink
    {
        public const int OpSprite = 1;
        public const int OpTriangles = 2;
        public const int OpPolygon = 3;
        public const int OpPolyline = 4;
        public const int OpCircle = 5;

        private readonly List<double> data = new List<double>(4096);
        private readonly WebSpriteCatalog catalog;
        private int petLengthIndex = -1;

        public DrawCommandBuffer(WebSpriteCatalog catalog)
        {
            this.catalog = catalog;
        }

        public void BeginFrame(int petCount)
        {
            data.Clear();
            data.Add(petCount);
        }

        public void BeginPet(SlugcatPose pose)
        {
            Vec2 offset = pose.CharacterRenderOffset;
            data.Add(pose.CharacterRenderScale);
            data.Add(offset.X);
            data.Add(offset.Y);
            petLengthIndex = data.Count;
            data.Add(0);
        }

        public void EndPet()
        {
            data[petLengthIndex] = data.Count - petLengthIndex - 1;
            petLengthIndex = -1;
        }

        public double[] ToArray() { return data.ToArray(); }

        public void DrawSprite(string element, Vec2 position, double rotation, double scaleX,
            double scaleY, double anchorX, double anchorY, Color tint, DmsSpriteSide side)
        {
            // Same zero-scale rule as the desktop renderer (Futile allows it).
            if (Math.Abs(scaleX) < 0.000001 || Math.Abs(scaleY) < 0.000001) return;
            WebSpriteCatalog.Entry entry;
            if (!catalog.TryGet(element, out entry)) return;
            Rectangle frame = entry.Element.Frame;
            RectangleF local = entry.Element.GetLocalRectangle(anchorX, anchorY);
            data.Add(OpSprite);
            data.Add(entry.AtlasIndex);
            data.Add(frame.X);
            data.Add(frame.Y);
            data.Add(frame.Width);
            data.Add(frame.Height);
            data.Add(position.X);
            data.Add(position.Y);
            data.Add(rotation);
            data.Add(scaleX);
            data.Add(scaleY);
            data.Add(local.X);
            data.Add(local.Y);
            data.Add(tint.ToArgb());
        }

        public void DrawTail(SlugcatPose pose, Color color)
        {
            Vec2[] vertices = SlugcatSpriteComposer.BuildOriginalTailMeshVertices(pose);
            int[,] triangles = SlugcatSpriteComposer.TailTriangles;
            int count = triangles.GetLength(0);
            data.Add(OpTriangles);
            data.Add(color.ToArgb());
            data.Add(count);
            for (int i = 0; i < count; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    Vec2 v = vertices[triangles[i, j]];
                    data.Add(v.X);
                    data.Add(v.Y);
                }
            }
        }

        public void FillPolygon(Color color, Vec2[] points)
        {
            data.Add(OpPolygon);
            data.Add(color.ToArgb());
            AddPoints(points);
        }

        public void DrawPolyline(Color color, double width, Vec2[] points)
        {
            data.Add(OpPolyline);
            data.Add(color.ToArgb());
            data.Add(width);
            AddPoints(points);
        }

        public void FillCircle(Vec2 center, double radius, Color color)
        {
            data.Add(OpCircle);
            data.Add(color.ToArgb());
            data.Add(center.X);
            data.Add(center.Y);
            data.Add(radius);
        }

        private void AddPoints(Vec2[] points)
        {
            data.Add(points.Length);
            for (int i = 0; i < points.Length; i++)
            {
                data.Add(points[i].X);
                data.Add(points[i].Y);
            }
        }
    }
}
