using Signum.Engine.Maps;
using Signum.Engine.Sync;

namespace Signum.Engine.Linq;

public class AliasGenerator
{

    readonly HashSet<string> usedAliases = new HashSet<string>();
    public bool isPostgres = Schema.Current.Settings.IsPostgres;

    int selectAliasCount = 0;
    public Alias NextSelectAlias()
    {
        return GetUniqueAlias("s" + (selectAliasCount++));
    }

    //In PostgreSQL 'UPDATE my_table set SET ...' fails: the parser reads the first 'set' as the SET keyword, not as the
    //table alias. SET is not a reserved keyword, so SqlEscape does not quote it (e.g. send_email_task -> set).
    static bool IsUnusableAlias(string alias, bool isPostgres) =>
        isPostgres && string.Equals(alias, "set", StringComparison.OrdinalIgnoreCase);

    public Alias GetUniqueAlias(string baseAlias)
    {
        if (!IsUnusableAlias(baseAlias, isPostgres) && usedAliases.Add(baseAlias))
            return new Alias(baseAlias, isPostgres);

        for (int i = 1; ; i++)
        {
            string alias = baseAlias + i;

            if (usedAliases.Add(alias))
                return new Alias(alias, isPostgres);

        }
    }

    public Alias Table(ObjectName objectName)
    {
        return new Alias(objectName);
    }

    public Alias Raw(string name)
    {
        return new Alias(name, isPostgres);
    }

    public Alias NextTableAlias(string tableName)
    {
        string abv = tableName.Any(char.IsUpper) ? new string(tableName.Where(c => char.IsUpper(c)).ToArray()) :
            tableName.Contains('_') ? new string(tableName.SplitNoEmpty('_').Select(s => s[0]).ToArray()) :
            tableName.Substring(0, 1);

        return GetUniqueAlias(abv);
    }

    public Alias CloneAlias(Alias alias)
    {
        if (alias.Name == null)
            throw new InvalidOperationException("Alias should have a name");

        return GetUniqueAlias(alias.Name + "b");
    }
}


public class Alias: IEquatable<Alias>
{
    public readonly bool isPostgres;
    public readonly string? Name; //Mutually exclusive
    public readonly ObjectName? ObjectName; //Mutually exclusive

    internal Alias(string name, bool isPostgres)
    {
        this.Name = name;
        this.isPostgres = isPostgres;
    }

    internal Alias(ObjectName objectName)
    {
        this.ObjectName = objectName;
    }

    public bool Equals(Alias? other)
    {
        if (other == null)
            return false;

        return this.Name == other.Name && object.Equals(this.ObjectName, other.ObjectName);
    }

    public override bool Equals(object? obj)
    {
        return obj is Alias && Equals((Alias)obj);
    }

    public override int GetHashCode()
    {
        return this.Name == null? this.ObjectName!.GetHashCode(): this.Name.GetHashCode();
    }

    public override string ToString()
    {
        return Name?.SqlEscape(isPostgres) ?? ObjectName!.ToString();
    }
}
