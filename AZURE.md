# הקמה ב־Azure

נבדק מול התיעוד של מיקרוסופט ב־16.12.2026. שמות הכפתורים בפורטל עשויים להשתנות מעט.

כל המשאבים באותו מנוי, ב־Resource group אחד (למשל `maoz-portal`), ובאותו אזור של ה־App Service.

## 1. מסד נתונים

### יצירה

ב־portal.azure.com מחפשים **SQL databases** ואז **Create**.

| לשונית | שדה | ערך |
|---|---|---|
| Basics | Resource group | `maoz-portal` |
| | Database name | `MaozProcedures` |
| | Server → Create new | שם ייחודי, למשל `maoz-sql`, והאזור של ה־App Service |
| | Authentication method | Use SQL authentication, עם שם מנהל וסיסמה חזקה. שומרים במנהל סיסמאות |
| | Want to use SQL elastic pool | No |
| | Workload environment | Production |
| | Compute + storage → Configure database | במודל ה־DTU: **Standard, 10 DTUs (S0)** |
| | Backup storage redundancy | Geo-redundant, או Locally redundant אם הנתונים חייבים להישאר באזור |
| Networking | Connectivity method | Public endpoint |
| | Allow Azure services and resources to access this server | **No** (אחרת גם שירותים של לקוחות אחרים ב־Azure יכולים לנסות להתחבר) |
| | Add current client IP address | Yes |
| | Minimum TLS version | TLS 1.2 |
| Additional settings | Use existing data | None |

מסיימים ב־**Review + create** ואז **Create**.

**לא לבחור Serverless או את המסלול החינמי.** המערכת בודקת את תור המיילים כל כמה שניות, ולכן המסד לא יירדם אף פעם: ב־Serverless תשלמו על פעילות רצופה, ובמסלול החינמי המכסה תיגמר והמסד ייחסם עד סוף החודש.

### משתמש ייעודי למערכת

מתחברים ב־SQL Server Management Studio:

- Server name: ‏`maoz-sql.database.windows.net`
- Authentication: ‏SQL Server Authentication, עם פרטי המנהל
- Options → Connect to database: ‏`MaozProcedures` (לא `master`)

ומריצים, עם סיסמה ארוכה משלכם בלי `;` ובלי גרשיים:

```sql
CREATE USER maoz_app WITH PASSWORD = '<סיסמה>';
ALTER ROLE db_owner ADD MEMBER maoz_app;
```

ההרשאה `db_owner` היא על המסד הזה בלבד, והיא נדרשת כי המערכת יוצרת ומעדכנת את הטבלאות לבד. לא מריצים שום סקריפט נוסף.

### גישה מהאתר

1. ב־App Service: ‏**Properties**. מעתיקים את הכתובות מ־**Outbound IP Addresses** וגם מ־**Additional Outbound IP Addresses**.
2. ב־SQL server: ‏**Networking → Firewall rules**. מוסיפים כלל לכל כתובת (Start ו־End זהים) ו־**Save**.

אם משנים את רמת ה־App Service, הכתובות עלולות להשתנות וצריך לעדכן. ברמת Premium V4 אין כתובות קבועות, ושם צריך חיבור ברשת פרטית.

### חיבור

ב־App Service: ‏**Settings → Environment variables → Connection strings → Add**

- Name: ‏`Maoz`
- Type: ‏`SQLAzure`
- Value:

```text
Server=tcp:maoz-sql.database.windows.net,1433;Database=MaozProcedures;User ID=maoz_app;Password=<סיסמה>;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;
```

### גיבוי

פעיל לבד, וניתן לשחזר לכל נקודה ב־7 הימים האחרונים. להארכה עד 35 יום: ב־SQL server, ‏**Backups → Retention policies**.

## 2. מיילים: Azure Communication Services

> **השירות ייסגר ב־30.9.2028** ונמצא במצב תחזוקה. לפי מיקרוסופט עדיין אפשר להקים בו משאבי מייל חדשים, אבל זה עשוי להשתנות בכל רגע.
> [ההודעה הרשמית](https://learn.microsoft.com/en-us/azure/communication-services/acs-retirement-and-breaking-changes-guide)

### א. משאב הדואר

מחפשים **Email Communication Services → Create**. בוחרים Resource group, שם (`maoz-email`) ו־Data location, למשל Europe. ואז **Review + create → Create**.

אם היצירה נחסמת כאן או בסעיף ג, השירות כבר נסגר ללקוחות חדשים ועוברים לחלופה שבסוף.

### ב. הדומיין

מומלץ תת־דומיין, למשל `notify.maoz-med.com`, כדי לא לגעת בהגדרות המייל הקיימות של מעוז. צריך את מי שמנהל להם את ה־DNS.

1. במשאב: **Provision Domains → Add domain → Custom domain**. מזינים את הדומיין פעמיים, ואז **Confirm → Add**.
2. **Verify Domain**: מעתיקים את רשומת ה־TXT ל־DNS, ממתינים 15–30 דקות ומאשרים. המצב צריך להיות **Verified**.
3. **Configure** ליד SPF, ‏DKIM ו־DKIM2. מעתיקים בדיוק את הערכים שהפורטל מציג: SPF הוא TXT, ושני ה־DKIM הם CNAME. ממתינים עד שכולם Verified.

אם בכל זאת משתמשים בדומיין הראשי: אסור שיהיו שתי רשומות SPF. ממזגים את ה־`include` לרשומה הקיימת.

### ג. משאב התקשורת

1. מחפשים **Communication Services → Create**. השם `maoz-communication`, ו־**Data location זהה לסעיף א**, אחרת אי אפשר לחבר ביניהם.
2. בתוכו: **Email → Domains → Connect domain**, בוחרים את הדומיין ו־**Connect**.
3. **Keys**: מעתיקים את **Connection string** של Primary key.

### ד. הגדלת המכסה, לפני שמתחילים לעבוד

ברירת המחדל היא 30 מיילים בדקה ו־**100 בשעה**. כל הדרכה, תזכורת **וכל קוד כניסה** הם מייל אחד, כך ששליחה ל־300 עובדים תימשך כשלוש שעות ובזמן הזה גם קודי כניסה יתעכבו.

פותחים **Support request** ב־Azure ומבקשים הגדלה, עם הפרטים: שם החברה, מזהה המנוי, שם משאב התקשורת, כמות צפויה לדקה, לשעה וליום, והסבר שמדובר בהודעות מערכת לעובדים ולא בדיוור שיווקי. הטיפול עד 72 שעות והאישור אינו אוטומטי.

כשהמכסה נגמרת, המערכת ממתינה וממשיכה לבד. שום מייל לא הולך לאיבוד, וקודי כניסה נשלחים ראשונים.

### ה. חיבור למערכת

ב־App Service: ‏**Settings → Environment variables → App settings**

| שם | ערך |
|---|---|
| `Mail__Mode` | `Azure` |
| `Mail__ConnectionString` | מה שהועתק מ־Keys |
| `Mail__From` | `donotreply@notify.maoz-med.com` |
| `App__BaseUrl` | כתובת האתר, כולל https |
| `App__FirstAdminEmail` | המייל של מנהל המערכת הראשון |
| `App__FirstAdminName` | שמו |
| `Storage__ConnectionString` | מ־Storage account → Access keys (לסרטונים ולנספחים). באותו חשבון, ב־Configuration, ‏**Allow Blob anonymous access** חייב להיות Enabled, אחרת ההעלאה תיכשל. הקונטיינר נוצר לבד |

השם שמוצג לנמענים נקבע ב־Azure: ‏Provision Domains → הדומיין → **MailFrom Addresses**. ייתכן שהשינוי ייפתח רק אחרי הגדלת המכסה.

### ו. בדיקה

לוחצים **Apply**, מעלים את האתר ומפעילים **Always On** ב־Configuration → General settings. בעלייה הראשונה נוצרות הטבלאות, ומייל הזמנה נשלח למנהל המערכת. אם הוא לא הגיע, בודקים ספאם ואת `LastError` בטבלה `OutgoingMails`.

## חלופה למיילים, אם למעוז יש Microsoft 365

שליחה מתיבת דואר של הארגון דרך Microsoft Graph או High Volume Email. אלה החלופות שמיקרוסופט ממליצה עליהן במקום השירות שנסגר. נדרשת התאמה קטנה בקוד, במקום אחד: מימוש נוסף של `IMailTransport`.
