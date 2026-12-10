using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace Facts.DiffPlex
{
    public class WpfSplitterLayoutFacts
    {
        [Theory]
        [InlineData("Facts.DiffPlex.DiffViewer.xaml")]
        [InlineData("Facts.DiffPlex.SideBySideDiffViewer.xaml")]
        public void Splitter_is_aligned_to_the_right_edge_of_the_old_pane(string resourceName)
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
            Assert.NotNull(stream);
            var xaml = XDocument.Load(stream);
            var splitter = xaml.Descendants().Single(element => element.Name.LocalName == "GridSplitter");

            Assert.Equal("Right", (string)splitter.Attribute("HorizontalAlignment"));
        }
    }
}
