# פורטל הנהלים של מעוז

ניהול נהלים והדרכות: תוכן, סרטון ושאלון, שליחה לפי סיווג עובדים, תזכורות ומעקב ביצוע.

- `client` – Angular 15
- `server` – ‎.NET 10: ‏`Entity`, ‏`DAL`, ‏`BLL`, ‏`WebApi`, ‏`Tests`
- `demo` – הדמו שאושר

## הפעלה במחשב הפיתוח

דרושים Node,‏ .NET SDK 10 ו־SQL Server LocalDB.

שרת (יוצר לבד את מסד הנתונים `MaozProcedures`):

```powershell
dotnet run --project server/WebApi
```

לקוח, בחלון נוסף:

```powershell
npm --prefix client install
```

```powershell
npm --prefix client start
```

הכתובת: http://localhost:4210

**כניסה ראשונה:** המשתמש הראשון הוא `admin@maoz.test`. בפיתוח לא נשלחים מיילים אמיתיים: כל מייל נשמר כקובץ HTML בתיקייה `server/WebApi/App_Data/mails`. פותחים שם את מייל ההזמנה, קובעים סיסמה, ובכל כניסה לוקחים משם את הקוד.

בדיקות:

```powershell
dotnet test server/Tests
```

## העלאה לשרת

```powershell
npm --prefix client run build
```

```powershell
dotnet publish server/WebApi -c Release -o publish
```

הבנייה של הלקוח נכנסת ל־`server/WebApi/wwwroot`, ולכן מעלים אתר אחד. ב־App Service צריך להפעיל **Always On** (אחרת התזכורות והשליחות המתוזמנות לא ירוצו) ולהשתמש במופע אחד.

הקמת המסד והמיילים ב־Azure צעד אחר צעד: [AZURE.md](AZURE.md)

את ההגדרות מזינים כמשתני סביבה בשרת, לא בקוד:

| הגדרה | תוכן |
|---|---|
| `ConnectionStrings__Maoz` | מסד הנתונים של מעוז |
| `App__BaseUrl` | כתובת האתר, לקישורים במיילים |
| `App__FirstAdminEmail`, ‏`App__FirstAdminName` | מנהל המערכת הראשון. נדרש רק בהרצה הראשונה |
| `Mail__Mode`, ‏`Mail__ConnectionString`, ‏`Mail__From` | שירות המיילים של Azure. לשרת דואר אחר: `Mail__Mode=Smtp` עם `Mail__Host`, ‏`Mail__Port`, ‏`Mail__UserName`, ‏`Mail__Password` |
| `Storage__ConnectionString`, ‏`Storage__Container` | אחסון הסרטונים והנספחים ב־Azure |

מבנה מסד הנתונים מתעדכן לבד בעליית השרת.

## כללי העבודה של המערכת

- ציון עובר הוא 80. מי שנכשל חייב ללמוד שוב לפני ניסיון נוסף.
- נוהל שנתי נרשם בנפרד לכל שנה. אם מחזור קודם לא הושלם, החדש מחליף אותו.
- תזכורת אוטומטית נשלחת אחת לשבוע, לנהלים שנתיים בלבד. לשאר הסוגים יש כפתור תזכורת.
- שליחות ותזכורות יוצאות בין 8:00 ל־19:00, בכל ימות השבוע.
- עובד שמסומן כחדש מקבל מיד את כל הנהלים השנתיים המתאימים לסיווגו, ואת הנהלים לעובד חדש.
- עובדים לא נמחקים אלא מושבתים, כדי לשמור על היסטוריית ההדרכות.
