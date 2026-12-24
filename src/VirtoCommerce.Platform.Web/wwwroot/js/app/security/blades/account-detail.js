angular.module('platformWebApp').controller('platformWebApp.accountDetailController', [
    '$scope', 'platformWebApp.bladeNavigationService', 'platformWebApp.metaFormsService', 'platformWebApp.accounts', 'platformWebApp.authService',
    'platformWebApp.userManagementOptions', 'platformWebApp.accountOptions',
    function ($scope, bladeNavigationService, metaFormsService, accounts, authService, userManagementOptions, accountOptions) {
        var blade = $scope.blade;
        blade.updatePermission = 'platform:security:update';
        blade.isLinkSent = false;

        blade.refresh = function (parentRefresh) {
            var entity = parentRefresh ? blade.currentEntity : blade.data;
            accounts.get({ id: entity.userName }, function (data) {
                initializeBlade(data);
                if (parentRefresh) {
                    blade.parentBlade.refresh();
                }
            },
                function (error) {
                    bladeNavigationService.setError(error, blade);
                });
        };

        function setToolbarCommands() {

            // an account the signed-in user may not manage (an administrator, or roles it could not assign) gets no commands:
            // the platform refuses them anyway
            if (blade.canManage === false) {
                blade.toolbarCommands = [];
                return;
            }

            // Passwords of other users are set in the Sign-in methods blade (a temporary password, platform:security:update:credentials)
            blade.toolbarCommands = commands.filter((item) => item.meta !== blade.accountLockedState);
        }

        function initializeBlade(data) {
            blade.currentEntity = angular.copy(data);
            blade.origEntity = data;
            // changing the account type of an existing user needs its own permission; the account type Administrator is
            // given or taken only with platform:security:update:administrator
            var canManageAdministrators = authService.checkPermission('platform:security:update:administrator');
            blade.accountTypeReadOnly = !authService.checkPermission('platform:security:update:accounttype') ||
                (!canManageAdministrators && (blade.currentEntity.userType || '').toLowerCase() === 'administrator');
            accountOptions.load().then(function (options) {
                blade.accountTypeItems = _.filter(options ? options.accountTypes : [], function (x) {
                    return canManageAdministrators || x.key !== 'Administrator' || x.key === blade.currentEntity.userType;
                });
                blade.accountStatusItems = options ? options.accountStatuses : [];
            });
            userManagementOptions.load(blade.currentEntity.id, null, false).then(function (options) {
                blade.canManage = options.canManage;
                blade.managementDenialReasons = options.managementDenialReasons || [];
                blade.accountTypeReadOnly = blade.accountTypeReadOnly || !blade.canManage;
                setToolbarCommands();
            });
            isAccountlocked(blade.currentEntity.id)
                .then(function (isAccountlockedResult) {
                    blade.accountIsLocked = isAccountlockedResult.locked;
                    blade.accountLockedState = blade.accountIsLocked ? "Locked" : "Unlocked";

                    setToolbarCommands();
                });

            blade.isLoading = false;
        }

        function isAccountlocked(id) {
            return accounts.locked({ id: id }).$promise;
        }

        blade.metaFields = metaFormsService.getMetaFields("accountDetails");

        function isDirty() {
            return !angular.equals(blade.currentEntity, blade.origEntity) && blade.hasUpdatePermission();
        }

        blade.sendLink = function () {
            if (!blade.isLinkSent && !blade.isLoading && blade.currentEntity.email === blade.origEntity.email) {
                blade.isLoading = true;
                accounts.verifyEmail({ userId: blade.currentEntity.id }, null, () => {
                    blade.isLinkSent = true;
                    blade.isLoading = false;
                });
            }
        };

        $scope.setForm = function (form) {
            $scope.formScope = form;
        };

        $scope.saveChanges = function () {
            blade.isLoading = true;

            accounts.update({}, blade.currentEntity, function (result) {
                if (result.succeeded) {
                    blade.refresh(true);
                }
                else {
                    bladeNavigationService.setError(result.errors.join(' '), blade);
                }
            }, function (error) {
                bladeNavigationService.setError(error, blade);
                // a refusal: show what is stored, the reason stays above the form
                if (error.status === 403) {
                    blade.refresh(false);
                    // the list next to it shows the account as it was read before
                    if (blade.parentBlade && angular.isFunction(blade.parentBlade.refresh)) {
                        blade.parentBlade.refresh();
                    }
                }
            });
        };

        // An SSO sign-in links by email and a set-password link goes to it: another user's email is changed only with platform:security:update:credentials
        blade.canChangeEmail = () => {
            return !!blade.currentEntity && (blade.currentEntity.id === authService.id ||
                authService.checkPermission('platform:security:update:credentials', blade.securityScopes));
        };

        blade.hasVerifyEmailPermission = () => {
            return authService.checkPermission('platform:security:verifyEmail', blade.securityScopes);
        };

        blade.onClose = function (closeCallback) {
            bladeNavigationService.showConfirmationIfNeeded(isDirty(), true, blade, $scope.saveChanges, closeCallback, "platform.dialogs.account-save.title", "platform.dialogs.account-save.message");
        };

        blade.headIcon = 'fas fa-key';

        const commands = [
            {
                name: "platform.commands.save",
                icon: 'fas fa-save',
                executeMethod: function () {
                    $scope.saveChanges();
                },
                canExecuteMethod: isDirty,
                permission: blade.updatePermission,
                meta: "Save"
            },
            {
                name: "platform.commands.reset",
                icon: 'fa fa-undo',
                executeMethod: function () {
                    angular.copy(blade.origEntity, blade.currentEntity);
                },
                canExecuteMethod: isDirty,
                permission: blade.updatePermission,
                meta: "Reset"
            },
            {
                name: "platform.commands.lock-account",
                icon: 'fa fa-lock',
                executeMethod: function () {
                    blade.isLoading = true;
                    accounts.lock({ id: blade.currentEntity.id }, null, function (result) {
                        if (result.succeeded) {
                            blade.accountLockedState = "Locked";
                            blade.accountIsLocked = true;
                            setToolbarCommands();
                        }
                        blade.isLoading = false;
                    }, function (error) {
                        bladeNavigationService.setError(error, blade);
                        blade.isLoading = false;
                    });
                },
                canExecuteMethod: function () {
                    if (blade.accountLockedState)
                        return blade.accountLockedState === "Unlocked";
                    return false;
                },
                permission: blade.updatePermission,
                meta: "Locked"
            },
            {
                name: "platform.commands.unlock-account",
                icon: 'fa fa-unlock-alt',
                executeMethod: function () {
                    blade.isLoading = true;
                    accounts.unlock({ id: blade.currentEntity.id }, null, function (result) {
                        if (result.succeeded) {
                            blade.accountLockedState = "Unlocked";
                            blade.accountIsLocked = false;
                            setToolbarCommands();
                        }
                        blade.isLoading = false;
                    }, function (error) {
                        bladeNavigationService.setError(error, blade);
                        blade.isLoading = false;
                    });
                },
                canExecuteMethod: function () {
                    if (blade.accountLockedState)
                        return blade.accountLockedState === "Locked";
                    return false;
                },
                permission: blade.updatePermission,
                meta: "Unlocked"
            }
        ];

        // actions on load
        blade.refresh(false);
    }]);
