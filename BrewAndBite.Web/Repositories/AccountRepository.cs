using BrewAndBite.Web.Models;

namespace BrewAndBite.Web.Repositories;

public sealed class AccountRepository(SqlStore db)
{
    private const string Select = """
        SELECT u.Id,u.FirebaseUid,u.Email,p.Name,p.Phone,u.Enabled,
        COALESCE((SELECT TOP(1) r.Name FROM UserRoles ur JOIN Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id ORDER BY r.Id),'Customer')
        FROM Users u JOIN CustomerProfiles p ON p.UserId=u.Id
        """;
    private static Account Map(Microsoft.Data.SqlClient.SqlDataReader r) =>
        new(r.GetInt32(0),r.GetString(1),r.GetString(2),r.GetString(3),r.GetString(4),r.GetBoolean(5),r.GetString(6));

    public Task<Account> SignIn(string uid,string email,string name) =>
        EnsureAccount(uid,email,name,"",verifiedSignIn:true);

    public Task Register(string uid,string email,string fullName,string phone) =>
        EnsureAccount(uid,email,fullName,phone,verifiedSignIn:false);

    private Task<Account> EnsureAccount(string uid,string email,string name,string phone,bool verifiedSignIn) =>
        db.Transaction(async (c,t) =>
    {
        var id = await c.Scalar<int>("SELECT Id FROM Users WITH(UPDLOCK,HOLDLOCK) WHERE FirebaseUid=@uid",t,("uid",uid));
        if (id == 0)
        {
            id = await c.Scalar<int>("INSERT Users(FirebaseUid,Email) OUTPUT inserted.Id VALUES(@uid,@email)",t,("uid",uid),("email",email));
            await c.Execute("""
                INSERT CustomerProfiles(UserId,Name,Phone) VALUES(@id,@name,@phone);
                INSERT UserRoles(UserId,RoleId) SELECT @id,Id FROM Roles WHERE Name='Customer';
                IF @@ROWCOUNT=0 THROW 51003,'The Customer role has not been seeded.',1;
                """,t,("id",id),("name",name),("phone",phone));
        }
        else if(verifiedSignIn)
        {
            await c.Execute("UPDATE Users SET Email=@email WHERE Id=@id",t,("email",email),("id",id));
        }
        var result = (await c.Read(Select+" WHERE u.Id=@id",Map,t,("id",id))).Single();
        if (!result.Enabled) throw new CafeException("This account has been disabled.");
        return result;
    });

    public async Task<Account?> Find(int id)
    {
        await using var c=await db.Open();
        return (await c.Read(Select+" WHERE u.Id=@id",Map,null,("id",id))).SingleOrDefault();
    }

    public async Task<List<Account>> Customers(string search, string access)
    {
        await using var c=await db.Open();
        return await c.Read(Select+"""
             WHERE EXISTS (SELECT 1 FROM UserRoles ur JOIN Roles r ON r.Id=ur.RoleId WHERE ur.UserId=u.Id AND r.Name='Customer')
             AND (@search='' OR CHARINDEX(@search,u.Email)>0 OR CHARINDEX(@search,p.Name)>0)
             AND (@access='' OR u.Enabled=CASE WHEN @access='enabled' THEN 1 ELSE 0 END)
             ORDER BY p.Name,u.Id
            """,Map,null,("search",search),("access",access));
    }

    public async Task Profile(int id, string name, string phone)
    {
        await using var c=await db.Open();
        await c.Execute("UPDATE CustomerProfiles SET Name=@name,Phone=@phone WHERE UserId=@id",null,("id",id),
            ("name",CafeRules.Required(name,100,"your name")),("phone",CafeRules.Phone(phone,false)));
    }

    public Task Access(int actor,int id,bool enabled) => db.Transaction(async (c,t)=>
    {
        var count=await c.Execute("""
            UPDATE Users SET Enabled=@enabled WHERE Id=@id AND NOT EXISTS(
            SELECT 1 FROM UserRoles ur JOIN Roles r ON ur.RoleId=r.Id WHERE ur.UserId=@id AND r.Name IN ('Admin','Staff'))
            """,t,("enabled",enabled),("id",id));
        if(count==0) throw new CafeException("Customer account was not found.");
        await c.Audit(t,actor,$"Customer {id} access {(enabled ? "enabled" : "disabled")}");
        return count;
    });
}
