using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaSegments;

namespace Emby.Server.Implementations.Dto
{
    /// <summary>
    /// Makes chapters out of the media segments of a video that has none of its own,
    /// so that players mark the intro and credits and can jump to and past them.
    /// </summary>
    public static class SegmentChapters
    {
        // Less than this between two marks is not worth a chapter of its own
        private const long Slack = 5 * TimeSpan.TicksPerSecond;

        /// <summary>
        /// Gets the chapters that show where the segments are.
        /// </summary>
        /// <param name="segments">The segments of the video.</param>
        /// <param name="runTimeTicks">The length of the video.</param>
        /// <returns>The chapters in order, none if there are no segments to show.</returns>
        public static List<ChapterInfo> From(IEnumerable<MediaSegmentDto> segments, long runTimeTicks)
        {
            var chapters = new List<ChapterInfo>();
            var end = 0L;
            foreach (var segment in segments.OrderBy(s => s.StartTicks))
            {
                var name = segment.Type switch
                {
                    MediaSegmentType.Intro => "Intro",
                    MediaSegmentType.Outro => "Credits",
                    MediaSegmentType.Recap => "Recap",
                    MediaSegmentType.Preview => "Preview",
                    _ => null
                };
                if (name is null || segment.StartTicks < end || segment.EndTicks <= segment.StartTicks || segment.StartTicks >= runTimeTicks)
                {
                    continue;
                }

                if (segment.StartTicks - end > Slack)
                {
                    Add(chapters, "Episode", end);
                }

                // A segment right after the one before it starts where that one ended
                Add(chapters, name, segment.StartTicks - end > Slack ? segment.StartTicks : end);
                end = segment.EndTicks;
            }

            if (chapters.Count > 0 && runTimeTicks - end > Slack)
            {
                Add(chapters, "Episode", end);
            }

            return chapters;
        }

        private static void Add(List<ChapterInfo> chapters, string name, long start)
            => chapters.Add(new ChapterInfo { Name = name, StartPositionTicks = start });
    }
}
