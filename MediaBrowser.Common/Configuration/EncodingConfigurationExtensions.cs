using System;
using System.Buffers;
using System.IO;
using MediaBrowser.Model.Configuration;

namespace MediaBrowser.Common.Configuration
{
    /// <summary>
    /// Class containing extension methods for working with the encoding configuration.
    /// </summary>
    public static class EncodingConfigurationExtensions
    {
        private static readonly SearchValues<char> _hexDigits = SearchValues.Create("0123456789abcdef");

        /// <summary>
        /// Gets the encoding options.
        /// </summary>
        /// <param name="configurationManager">The configuration manager.</param>
        /// <returns>The encoding options.</returns>
        public static EncodingOptions GetEncodingOptions(this IConfigurationManager configurationManager)
            => configurationManager.GetConfiguration<EncodingOptions>("encoding");

        /// <summary>
        /// Retrieves the transcoding temp path from the encoding configuration, falling back to a default if no path
        /// is specified in configuration. If the directory does not exist, it will be created.
        /// </summary>
        /// <param name="configurationManager">The configuration manager.</param>
        /// <returns>The transcoding temp path.</returns>
        /// <exception cref="UnauthorizedAccessException">If the directory does not exist, and the caller does not have the required permission to create it.</exception>
        /// <exception cref="NotSupportedException">If there is a custom path transcoding path specified, but it is invalid.</exception>
        /// <exception cref="IOException">If the directory does not exist, and it also could not be created.</exception>
        public static string GetTranscodePath(this IConfigurationManager configurationManager)
        {
            // Get the configured path and fall back to a default
            var transcodingTempPath = configurationManager.GetEncodingOptions().TranscodingTempPath;
            if (string.IsNullOrEmpty(transcodingTempPath))
            {
                transcodingTempPath = Path.Combine(configurationManager.CommonApplicationPaths.CachePath, "transcodes");
            }

            configurationManager.CommonApplicationPaths.CreateAndCheckMarker(transcodingTempPath, "transcode", true);
            return transcodingTempPath;
        }

        /// <summary>
        /// Checks whether a file in the transcoding folder was written by the server. The user can point that folder
        /// anywhere, including at their own media, so a cleanup may only ever touch files that pass this check.
        /// </summary>
        /// <param name="path">The path of the file.</param>
        /// <returns><c>true</c> if the name starts with the id every transcode and live stream buffer is named after.</returns>
        public static bool IsTranscodeFile(string path)
        {
            const int IdLength = 32;
            var name = Path.GetFileName(path.AsSpan());
            if (name.Length <= IdLength || name[..IdLength].ContainsAnyExcept(_hexDigits))
            {
                return false;
            }

            // What follows is a segment number (-1 for the fMP4 header) or the extension
            var rest = name[IdLength..].TrimStart('-').TrimStart("0123456789");
            return rest.Length > 0 && rest[0] == '.';
        }
    }
}
