# Login on behalf

## Overview

If you are an administrator or a support personnel on Virto Commerce based web store, you can log in under another user credentials. This functionality is called `Login on Behalf`. You may wish to do this to see what a user sees in the webpage, help to place an order and even make a payment on their behalf.

!!! note
    Every login on behalf session is recorded in the sign-in log, including who the operator
    was, which account they acted as, the IP address and the time. These records are always
    written and cannot be disabled.

## How it works
`Login on Behalf` feature which helps to increase the productivity of web store personnel. It also contributes significantly to customer satisfaction and brand loyalty while decreasing the number of abandoned carts.

When a user reports a problem with an order processing operation or a bug founded, support staff often need to look at the screen through the eyes of that person. This is especially important in cases where an error occurs in the application since it can be difficult to re-create the error.

Also, this “Login on Behalf” feature helps to efficiently work in-house on the site. For example, a more experienced admin can help a sale person to bulk adding of products from the Excel file, as well as perform other operations on the ecommerce site webpages.

## Step by step instruction

Sign-in into Virto Commerce Portal with Customer Support Account.

For example: support@virtocommerce.com.

!!! note
    Role and permission should be created and assigned properly. 

Select Contacts.

Use either full-text search or filter to find Customer. Ex: Oleg.

![](../media/login-on-behalf-image1.png)

Select Accounts, select Account (one customer can have several logins to different stores) and click 'Login on behalf`.

![](../media/login-on-behalf-image2.png)

Virto Commerce opens a new tab with storefront.

!!! note
    For security reason, need to re-enter you customer support login and password.

![](../media/login-on-behalf-image3.png)

If all is OK, you will login on behalf into customer account.

![](../media/login-on-behalf-image5.png)

And help customers to find the products, add products to the cart, complete the order, etc.

## Security

All actions take place inside the customer account, but `Created by` and `Modified by` are
recorded against the customer support account, not the customer.

To review login on behalf activity, open the account and use the **Sign-in log** widget, or
filter the sign-in log by the *On behalf* type. The log also shows the live session in
**Active sessions**, marked with the operator's name, where it can be terminated.

Reading the sign-in log requires the `platform:security:sign_in_log:read` permission.

!!! warning
    The `platform:security:loginOnBehalf` permission works only when it is assigned with a scope,
    and the scope limits login on behalf to the accounts that it covers. Without a scope the permission does not allow login on behalf, and neither does the
    Administrator role. Nobody can log in on behalf of an administrator. When the operator loses
    the permission or is locked out, their open login on behalf sessions end at the next token
    refresh. While logged in on behalf of a user, the operator has all permissions of that user,
    so grant `platform:security:loginOnBehalf` only to trusted support staff.
