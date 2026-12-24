angular.module('platformWebApp')
    .controller('platformWebApp.accountSignInMethodsController', [
        '$scope', '$translate', 'platformWebApp.accounts', 'platformWebApp.bladeNavigationService', 'platformWebApp.dialogService',
        function ($scope, $translate, accounts, bladeNavigationService, dialogService) {
            var blade = $scope.blade;
            blade.headIcon = 'fas fa-key';
            blade.title = 'platform.blades.account-sign-in-methods.title';
            blade.subtitle = 'platform.blades.account-sign-in-methods.subtitle';

            blade.refresh = function () {
                blade.isLoading = true;
                blade.error = undefined;

                accounts.getSignInMethods({ id: blade.userId }, function (data) {
                    blade.data = data;
                    blade.originalEntities = _.map(data.methods, function (x) { return { name: x.name, isActive: x.isCustom ? x.isActive : null }; });
                    blade.currentEntities = _.map(data.methods, function (x) {
                        return angular.extend({}, x, { keys: x.keys || [] });
                    });
                    blade.isLoading = false;
                }, function (error) {
                    bladeNavigationService.setError(error, blade);
                });
            };

            // A setting of the account is sent as true or false; null returns the method to the account type defaults
            function getStates() {
                return _.map(blade.currentEntities, function (x) { return { name: x.name, isActive: x.isCustom ? x.isActive : null }; });
            }

            // Switching a method to its account type default makes it follow the default again
            $scope.setCustom = function (method) {
                method.isCustom = method.isActive !== !!method.isActiveByDefault;
            };

            function resetToDefault(method) {
                method.isCustom = false;
                method.isActive = !!method.isActiveByDefault;
            }

            function hasCustom() {
                return _.some(blade.currentEntities, function (x) { return x.isCustom; });
            }

            function isDirty() {
                return !!blade.currentEntities && !angular.equals(getStates(), blade.originalEntities);
            }

            function findMethod(kind) {
                return _.find(blade.currentEntities, function (x) { return x.kind === kind; });
            }

            // Password must be active and saved as active before a password can be sent or set
            function isPasswordReady() {
                var password = findMethod('Password');
                var saved = password && _.findWhere(blade.data.methods, { name: password.name });
                return blade.data && password && password.isActive && saved && saved.isActive && !isDirty();
            }

            // A link goes to the user's own email (platform:security:update:signInKeys)
            function canSendLink() {
                return isPasswordReady() && blade.data.canUpdateKeys && blade.data.hasEmail;
            }

            // A temporary password is known to whoever sets it (platform:security:update:credentials)
            function canSetTemporaryPassword() {
                return isPasswordReady() && blade.data.canSetPassword;
            }

            // A localization key for Password, the provider's own name for the others
            $scope.getTitle = function (method) {
                return method.kind === 'Password' ? 'platform.blades.account-sign-in-methods.labels.password' : (method.displayName || method.name);
            };

            function translateTitle(method) {
                return $translate.instant($scope.getTitle(method));
            }

            // With every method off, the account can only use API keys
            $scope.isNoneActive = function () {
                return !_.isEmpty(blade.currentEntities) && !_.some(blade.currentEntities, function (x) { return x.isActive; });
            };

            $scope.isDisabledNow = function (method) {
                var saved = blade.data && _.findWhere(blade.data.methods, { name: method.name });
                return saved && saved.isActive && !method.isActive;
            };

            $scope.getKeyState = function (method) {
                var count = method.keys ? method.keys.length : 0;
                if (method.kind === 'Password') {
                    return count ? 'platform.blades.account-sign-in-methods.labels.password-set' : 'platform.blades.account-sign-in-methods.labels.no-password';
                }
                if (method.kind === 'OTP') {
                    return 'platform.blades.account-sign-in-methods.labels.one-time-code';
                }
                if (method.kind !== 'External') {
                    return count ? 'platform.blades.account-sign-in-methods.labels.keys-added' : 'platform.blades.account-sign-in-methods.labels.no-keys';
                }
                return count ? 'platform.blades.account-sign-in-methods.labels.linked' : 'platform.blades.account-sign-in-methods.labels.not-linked';
            };

            $scope.removeKey = function (method, key) {
                var isExternal = method.kind === 'External';
                dialogService.showConfirmationDialog({
                    id: 'confirmRemoveSignInKey',
                    title: isExternal ? 'platform.dialogs.unlink-sign-in-key.title' : 'platform.dialogs.revoke-sign-in-key.title',
                    message: isExternal ? 'platform.dialogs.unlink-sign-in-key.message' : 'platform.dialogs.revoke-sign-in-key.message',
                    messageValues: { method: translateTitle(method), key: key.name || key.id, user: blade.data.userName },
                    callback: function (confirmed) {
                        if (!confirmed) {
                            return;
                        }

                        blade.isLoading = true;
                        accounts.removeSignInKey({ id: blade.userId, name: method.name, keyId: key.id }, function () {
                            blade.refresh();
                            notifyChanged();
                        }, function (error) {
                            bladeNavigationService.setError(error, blade);
                        });
                    }
                });
            };

            function notifyChanged() {
                if (angular.isFunction(blade.onChanged)) {
                    blade.onChanged();
                }
            }

            function save() {
                var password = findMethod('Password');
                var disablesPassword = password && $scope.isDisabledNow(password) && password.keys.length > 0;
                var disablesAny = _.some(blade.currentEntities, $scope.isDisabledNow);
                // Every method turned off is named
                var turnedOff = _.filter(blade.currentEntities, $scope.isDisabledNow);

                var doSave = function () {
                    blade.isLoading = true;
                    accounts.updateSignInMethods({ id: blade.userId }, getStates(), function () {
                        blade.refresh();
                        notifyChanged();
                    }, function (error) {
                        bladeNavigationService.setError(error, blade);
                    });
                };

                if (!disablesAny) {
                    doSave();
                    return;
                }

                dialogService.showConfirmationDialog({
                    id: 'confirmDisableSignInMethods',
                    title: 'platform.dialogs.disable-sign-in-methods.title',
                    message: disablesPassword ? 'platform.dialogs.disable-sign-in-methods.message-password' : 'platform.dialogs.disable-sign-in-methods.message',
                    messageValues: {
                        user: blade.data.userName,
                        methods: _.map(turnedOff, translateTitle).join(', '),
                        note: $scope.isNoneActive() ? $translate.instant('platform.dialogs.disable-sign-in-methods.all-off', { user: blade.data.userName }) : ''
                    },
                    callback: function (confirmed) {
                        if (confirmed) {
                            doSave();
                        }
                    }
                });
            }

            function sendLink() {
                dialogService.showConfirmationDialog({
                    id: 'confirmSendSetPasswordLink',
                    title: 'platform.dialogs.send-set-password-link.title',
                    message: 'platform.dialogs.send-set-password-link.message',
                    messageValues: { user: blade.data.userName },
                    callback: function (confirmed) {
                        if (!confirmed) {
                            return;
                        }

                        blade.isLoading = true;
                        accounts.sendSetPasswordLink({ id: blade.userId }, {}, function () {
                            blade.isLoading = false;
                            blade.linkSent = true;
                        }, function (error) {
                            bladeNavigationService.setError(error, blade);
                        });
                    }
                });
            }

            function setTemporaryPassword() {
                var newBlade = {
                    id: 'accountTemporaryPassword',
                    temporaryPasswordUserId: blade.userId,
                    currentEntityId: blade.data.userName,
                    title: $translate.instant('platform.blades.account-sign-in-methods.labels.temporary-password-title', { user: blade.data.userName }),
                    subtitle: 'platform.blades.account-sign-in-methods.labels.temporary-password-subtitle',
                    controller: 'platformWebApp.accountResetPasswordController',
                    template: '$(Platform)/Scripts/app/security/blades/account-resetPassword.tpl.html',
                    onSuccessPasswordResetCallback: notifyChanged
                };
                bladeNavigationService.showBlade(newBlade, blade);
            }

            blade.toolbarCommands = [
                {
                    name: 'platform.commands.save', icon: 'fas fa-save',
                    executeMethod: save,
                    canExecuteMethod: function () { return blade.data && blade.data.canUpdateMethods && isDirty(); }
                },
                {
                    name: 'platform.commands.reset', icon: 'fa fa-undo',
                    executeMethod: function () {
                        _.each(blade.currentEntities, function (x) {
                            var saved = _.findWhere(blade.data.methods, { name: x.name });
                            x.isActive = saved.isActive;
                            x.isCustom = saved.isCustom;
                        });
                    },
                    canExecuteMethod: isDirty
                },
                {
                    name: 'platform.blades.account-sign-in-methods.commands.reset-to-defaults', icon: 'fas fa-history',
                    executeMethod: function () {
                        _.each(blade.currentEntities, resetToDefault);
                    },
                    canExecuteMethod: function () { return blade.data && blade.data.canUpdateMethods && hasCustom(); }
                },
                {
                    name: 'platform.blades.account-sign-in-methods.commands.send-link', icon: 'fas fa-envelope',
                    executeMethod: sendLink,
                    canExecuteMethod: canSendLink
                },
                {
                    name: 'platform.blades.account-sign-in-methods.commands.temporary-password', icon: 'fas fa-key',
                    executeMethod: setTemporaryPassword,
                    canExecuteMethod: canSetTemporaryPassword
                }
            ];

            blade.refresh();
        }]);
