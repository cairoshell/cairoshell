using System.Text.RegularExpressions;

namespace CairoDesktop.ExtensionManager.Packaging
{
    /// <summary>
    /// A GitHub repository, entered as "owner/repo" or as the address of any page within it
    /// </summary>
    public class RepositoryReference
    {
        private static readonly Regex Pattern = new Regex(
            @"^((https?://)?(www\.)?github\.com/)?(?<owner>[A-Za-z0-9-]+)/(?<name>[A-Za-z0-9._-]+?)(\.git)?/?$",
            RegexOptions.IgnoreCase);

        private static readonly Regex PagePattern = new Regex(
            @"^((https?://)?(www\.)?github\.com/[^/?#]+/[^/?#]+)[/?#].*$",
            RegexOptions.IgnoreCase);

        public string Owner { get; }

        public string Name { get; }

        public RepositoryReference(string owner, string name)
        {
            Owner = owner;
            Name = name;
        }

        public static bool TryParse(string input, out RepositoryReference repository)
        {
            repository = null;

            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            // Reduce links to a page within the repository, such as its releases, to the repository itself
            Match match = Pattern.Match(PagePattern.Replace(input.Trim(), "$1"));

            if (!match.Success || match.Groups["name"].Value.Trim('.').Length == 0)
            {
                return false;
            }

            repository = new RepositoryReference(match.Groups["owner"].Value, match.Groups["name"].Value);
            return true;
        }

        public override string ToString() => $"{Owner}/{Name}";
    }
}
